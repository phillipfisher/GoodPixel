using GoodPixel.App.Controls;
using GoodPixel.App.Infrastructure;
using GoodPixel.App.Resources.Strings;
using GoodPixel.App.Services;
using GoodPixel.Core;
using GoodPixel.Core.Feedback;
using GoodPixel.Core.Geometry;
using GoodPixel.Formats.Packages;
using GoodPixel.Formats.Progress;

namespace GoodPixel.App.Pages;

/// <summary>
/// Gameplay: Back, borderless canvas and palette only — no title, overall progress or extra buttons. Progress is
/// autosaved periodically, on back and when the app leaves the foreground.
/// </summary>
public sealed class PlayPage : AppPage
{
    private readonly PuzzlePackage _package;
    private readonly PaintBoard _board;
    private readonly PuzzleCanvas _canvas;
    private int _findColor = -1;
    private int _findNext;
    private readonly PalettePanel _palette;
    private readonly AutosavePolicy _autosave = new(SystemClock.Instance, TimeSpan.FromSeconds(4));
    private readonly HashSet<int> _touchedColors = [];
    private readonly Grid _layout = new();
    private readonly View _back;
    private readonly SemaphoreSlim _saveGate = new(1, 1);
    private IDispatcherTimer? _saveTimer;
    private bool _hasProgress;
    private bool _viewDirty;
    private bool _finished;
    private bool? _side;

    public PlayPage(PuzzlePackage package, PaintBoard board, ProgressState? state)
    {
        _package = package;
        _board = board;
        _hasProgress = state is not null;
        var colors = package.Image.Palette.Count;
        var selected = Math.Clamp((state?.SelectedColor ?? 1) - 1, 0, colors - 1);
        if (state is null)
        {
            selected = FirstIncomplete(0);
        }

        _canvas = new PuzzleCanvas(board, selected) { HighContrastGrid = AppServices.Current.Settings.Current.HighContrastGrid };
        if (state is not null)
        {
            _canvas.RestoreView(state.Zoom, state.CanvasPosition);
        }

        _palette = new PalettePanel(board, selected);
        _autosave.Reset(board.Revision);
        _canvas.PaintCell += OnPaintCell;
        _canvas.PaintCells += OnPaintCells;
        _canvas.ViewChanged += () => _viewDirty = true;
        _palette.ColorSelected += i =>
        {
            _canvas.SelectedIndex = i;
            _viewDirty = true;
        };
        _palette.ColorFindRequested += FindColor;
        _back = Ui.CircleButton(Icons.Back, AppResources.Back, LeaveAsync, 52);
        _back.Margin = new Thickness(Theme.PagePadding, 6, 0, 6);
        Body = _layout;
        Arrange(side: false);
    }

    protected override void OnAppearing()
    {
        base.OnAppearing();
        App.Backgrounding += OnBackgrounding;
        AppServices.Current.Library.Changed += OnLibraryChanged;
        AppServices.Current.Settings.Changed += OnSettingsChanged;
        DeviceDisplay.Current.KeepScreenOn = true;
        _saveTimer ??= Dispatcher.CreateTimer();
        _saveTimer.Interval = TimeSpan.FromSeconds(1);
        _saveTimer.Tick += OnSaveTick;
        _saveTimer.Start();
    }

    protected override void OnDisappearing()
    {
        base.OnDisappearing();
        App.Backgrounding -= OnBackgrounding;
        AppServices.Current.Library.Changed -= OnLibraryChanged;
        AppServices.Current.Settings.Changed -= OnSettingsChanged;
        DeviceDisplay.Current.KeepScreenOn = false;
        if (_saveTimer is not null)
        {
            _saveTimer.Tick -= OnSaveTick;
            _saveTimer.Stop();
        }

        _canvas.CancelGestures();
        _ = SaveAsync();
    }

    protected override bool OnBackButtonPressed()
    {
        if (IsDialogOpen)
        {
            return base.OnBackButtonPressed();
        }

        _ = LeaveAsync();
        return true;
    }

    protected override void OnSizeAllocated(double width, double height)
    {
        base.OnSizeAllocated(width, height);
        if (width <= 0 || height <= 0)
        {
            return;
        }

        // Landscape phones and wide tablets put the palette beside the canvas.
        var side = width > height * 1.15;
        if (side != _side)
        {
            Arrange(side);
        }

        var panelWidth = side ? Math.Clamp(width * 0.26, 200, 320) : Math.Min(width, 720);
        _palette.Configure(side, panelWidth, side ? height : height * 0.4);
        if (side)
        {
            _palette.WidthRequest = panelWidth;
        }
    }

    private void Arrange(bool side)
    {
        _side = side;
        _layout.Clear();
        _layout.RowDefinitions.Clear();
        _layout.ColumnDefinitions.Clear();
        _palette.WidthRequest = -1;
        if (side)
        {
            _layout.ColumnDefinitions.Add(new ColumnDefinition(GridLength.Star));
            _layout.ColumnDefinitions.Add(new ColumnDefinition(GridLength.Auto));
            _layout.RowDefinitions.Add(new RowDefinition(GridLength.Auto));
            _layout.RowDefinitions.Add(new RowDefinition(GridLength.Star));
            _layout.Add(_back, 0, 0);
            _layout.Add(_canvas, 0, 1);
            _palette.Margin = new Thickness(8, 12, 12, 12);
            _palette.VerticalOptions = LayoutOptions.Center;
            _layout.Add(_palette, 1, 0);
            Grid.SetRowSpan(_palette, 2);
        }
        else
        {
            _layout.RowDefinitions.Add(new RowDefinition(GridLength.Auto));
            _layout.RowDefinitions.Add(new RowDefinition(GridLength.Star));
            _layout.RowDefinitions.Add(new RowDefinition(GridLength.Auto));
            _layout.Add(_back, 0, 0);
            _layout.Add(_canvas, 0, 1);
            _palette.Margin = new Thickness(0);
            _palette.VerticalOptions = LayoutOptions.End;
            _palette.MaximumWidthRequest = 720;
            _layout.Add(_palette, 0, 2);
            Grid.SetRowSpan(_palette, 1);
        }
    }

    /// <summary>Owner-requested help: jump to the next unsolved pixel of a colour, cycling on repeat.</summary>
    private void FindColor(int color)
    {
        _canvas.SelectedIndex = color;
        var p = _board.Puzzle;
        var start = _findColor == color ? _findNext : 0;
        var found = _board.FindUnsolved(color, start);
        if (found < 0)
        {
            _findColor = -1;
            SemanticScreenReader.Default.Announce(Labels.Format(AppResources.A11yColorComplete, color + 1));
            return;
        }

        _findColor = color;
        _findNext = found + 1;
        _canvas.FocusCell(found % p.Width, found / p.Width, animate: !Motion.Reduced);
        _viewDirty = true;
        SemanticScreenReader.Default.Announce(Labels.Format(AppResources.A11yFoundPixel, color + 1));
    }

    private int FirstIncomplete(int from)
    {
        var n = _board.Puzzle.Palette.Count;
        for (var k = 0; k < n; k++)
        {
            var i = (from + k) % n;
            if (!_board.IsColorComplete(i))
            {
                return i;
            }
        }

        return 0;
    }

    private void OnPaintCell(int x, int y, bool holdStart)
    {
        if (_finished)
        {
            return;
        }

        if (holdStart)
        {
            AppServices.Current.Feedback.Emit(FeedbackKind.PaintActivated);
        }

        var outcome = Paint(x, y);
        AppServices.Current.Feedback.Outcome(outcome);
        AfterPaint(outcome == PaintOutcome.Completed);
    }

    private void OnPaintCells(IReadOnlyList<GridCell> cells)
    {
        if (_finished)
        {
            return;
        }

        var completed = false;
        foreach (var c in cells)
        {
            var outcome = Paint(c.X, c.Y);
            AppServices.Current.Feedback.Outcome(outcome);
            if (outcome == PaintOutcome.Completed)
            {
                completed = true;
                break;
            }
        }

        AfterPaint(completed);
    }

    private PaintOutcome Paint(int x, int y)
    {
        if (!_board.Puzzle.InBounds(x, y))
        {
            return PaintOutcome.NotPlayable;
        }

        var before = _board.PaintedAt(x, y);
        var outcome = _board.Paint(x, y, _palette.Selected, AppServices.Current.Settings.Current.SmartFill);
        if (outcome.ChangedState())
        {
            _touchedColors.Add(_palette.Selected);
            if ((uint)before < (uint)_board.Puzzle.Palette.Count)
            {
                _touchedColors.Add(before);
            }
        }

        return outcome;
    }

    private void AfterPaint(bool completed)
    {
        if (_touchedColors.Count > 0)
        {
            _canvas.Refresh();
            _palette.UpdateProgress(_touchedColors);
            if (_touchedColors.Contains(_palette.Selected) && _board.IsColorComplete(_palette.Selected))
            {
                SemanticScreenReader.Default.Announce(Labels.Format(AppResources.A11yColorComplete, _palette.Selected + 1));
            }

            _touchedColors.Clear();
            _autosave.MarkChanged(_board.Revision);
        }

        if (completed)
        {
            _ = FinishAsync();
        }
    }

    private async Task FinishAsync()
    {
        _finished = true;
        _canvas.CancelGestures();
        await SaveAsync(force: true);
        await Nav.ReplaceAsync(new CompletionPage(_package, celebrate: true));
    }

    private async Task LeaveAsync()
    {
        _canvas.CancelGestures();
        await SaveAsync();
        await Nav.PopAsync();
    }

    private void OnSaveTick(object? sender, EventArgs e)
    {
        if (_autosave.IsDue)
        {
            _ = SaveAsync();
        }
    }

    private void OnBackgrounding(object? sender, EventArgs e)
    {
        _canvas.CancelGestures();
        _ = SaveAsync();
    }

    private void OnSettingsChanged(object? sender, Storage.Settings.AppSettings s) => Dispatcher.Dispatch(() =>
    {
        if (_canvas.HighContrastGrid != s.HighContrastGrid)
        {
            _canvas.HighContrastGrid = s.HighContrastGrid;
            _canvas.InvalidateSurface();
        }
    });

    private void OnLibraryChanged(object? sender, EventArgs e) => Dispatcher.Dispatch(async () =>
    {
        // A verified revoke notice disables active play immediately; nothing more is saved for it.
        if (!_finished && AppServices.Current.Library.Official.IsRevoked(_package.PuzzleId))
        {
            _finished = true;
            _canvas.CancelGestures();
            await AlertAsync(Icons.Warning, AppResources.UnavailableTitle, AppResources.RevokedMessage);
            await Nav.PopAsync();
        }
    });

    /// <summary>Saves when something changed. Untouched puzzles never create progress (so they stay out of My Artwork).</summary>
    private async Task SaveAsync(bool force = false)
    {
        var dirty = _autosave.IsDirty || (_hasProgress && _viewDirty);
        if ((!dirty && !force) || AppServices.Current.Library.Official.IsRevoked(_package.PuzzleId))
        {
            return;
        }

        if (_board.Revision == 0 && !_hasProgress)
        {
            return;
        }

        await _saveGate.WaitAsync();
        try
        {
            var revision = _board.Revision;
            var painted = _board.SnapshotPainted();
            var state = new ProgressState
            {
                PuzzleId = _package.PuzzleId,
                PuzzleHash = _package.Sha256,
                SelectedColor = _palette.Selected + 1,
                Zoom = _canvas.Viewport.Zoom,
                CanvasPosition = _canvas.Viewport.Center,
                LastPlayed = DateTimeOffset.UtcNow,
            };
            var correct = _board.CorrectCount;
            await Task.Run(() => AppServices.Current.Library.SaveProgressAsync(_package, state, painted, correct));
            _autosave.MarkCommitted(revision);
            _hasProgress = true;
            _viewDirty = false;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Toast(AppResources.SaveFailed);
        }
        finally
        {
            _saveGate.Release();
        }
    }
}
