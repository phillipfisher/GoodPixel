namespace GoodPixel.Core;

public enum CellState
{
    NotPlayable,
    Uncolored,
    Wrong,
    Correct,
}

public enum PaintOutcome
{
    /// <summary>Outside the image or a transparent pixel.</summary>
    NotPlayable,

    /// <summary>Already correct and locked; nothing changes.</summary>
    Locked,

    /// <summary>Same wrong colour already present; nothing changes.</summary>
    NoChange,

    /// <summary>Smart Fill rejected a mismatching colour; nothing changes.</summary>
    IgnoredBySmartFill,

    /// <summary>Cell now shows a (new) wrong colour.</summary>
    Wrong,

    /// <summary>Cell became correct and locked.</summary>
    Correct,

    /// <summary>Cell became correct and this completed the artwork.</summary>
    Completed,
}

public static class PaintOutcomeExtensions
{
    public static bool ChangedState(this PaintOutcome outcome) =>
        outcome is PaintOutcome.Wrong or PaintOutcome.Correct or PaintOutcome.Completed;
}
