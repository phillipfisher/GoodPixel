using GoodPixel.Content.Protocol;

namespace GoodPixel.Content.Sync;

/// <summary>What happened to a verified notice during reconciliation.</summary>
public enum NoticeOutcome
{
    /// <summary>Accepted as the new state for its puzzle.</summary>
    Applied,

    /// <summary>Sequence lower than the accepted one (replay/regression).</summary>
    Stale,

    /// <summary>Same transaction or an equivalent action at the accepted sequence.</summary>
    Duplicate,

    /// <summary>Conflicting notice at the same sequence lost to a more restrictive one (revoke &gt; retire &gt; reinstate).</summary>
    ConflictLost,

    /// <summary>The notice's optional target hash/transaction differs from the local package (non-revoke notices only).</summary>
    TargetMismatch,
}

/// <summary>Local effect to perform.</summary>
public enum ContentActionKind
{
    /// <summary>Hide from Discover; keep started artwork playable.</summary>
    Retire,

    /// <summary>Delete package and progress; hide everywhere.</summary>
    Revoke,

    /// <summary>Make available again (download again if missing).</summary>
    Reinstate,
}

/// <summary>A local effect for a puzzle.</summary>
/// <param name="Kind">Effect.</param>
/// <param name="PuzzleId">Puzzle UUID.</param>
public sealed record ContentAction(ContentActionKind Kind, Guid PuzzleId);

/// <summary>Per-notice decision.</summary>
/// <param name="Notice">The notice.</param>
/// <param name="Outcome">Outcome.</param>
public sealed record NoticeDecision(VerifiedNotice Notice, NoticeOutcome Outcome);

/// <summary>A state change to persist, with the notice that caused it.</summary>
/// <param name="State">New state.</param>
/// <param name="Evidence">The applied notice.</param>
public sealed record NoticeStateChange(PuzzleNoticeState State, VerifiedNotice Evidence);

/// <summary>Deterministic result of <see cref="NoticeReconciler.Reconcile"/>.</summary>
/// <param name="Decisions">One decision per input notice, in processing order.</param>
/// <param name="Actions">Local effects (at most one per puzzle), ordered by puzzle UUID.</param>
/// <param name="StateChanges">States to persist (after performing <paramref name="Actions"/>).</param>
/// <param name="FinalStates">All states after reconciliation.</param>
public sealed record ReconciliationPlan(
    IReadOnlyList<NoticeDecision> Decisions,
    IReadOnlyList<ContentAction> Actions,
    IReadOnlyList<NoticeStateChange> StateChanges,
    IReadOnlyDictionary<Guid, PuzzleNoticeState> FinalStates);

/// <summary>
/// Pure, deterministic notice reconciliation. Per puzzle UUID, the highest positive sequence wins; lower sequences are
/// stale; gaps are allowed (notices may arrive out of order or be indexed late). At an equal sequence the most
/// restrictive action wins (revoke &gt; retire &gt; reinstate) until an authorized higher sequence. Revoked puzzles that
/// still have a package or progress are revoked again (self-healing after interruption). Personal puzzles never receive actions.
/// </summary>
public static class NoticeReconciler
{
    /// <summary>Reconciles verified notices with the current state.</summary>
    /// <param name="currentStates">Persisted notice states.</param>
    /// <param name="localPuzzles">Local info for every UUID in <paramref name="currentStates"/> and <paramref name="notices"/> that exists locally.</param>
    /// <param name="notices">Verified, confirmed notices (any order; duplicates allowed).</param>
    public static ReconciliationPlan Reconcile(
        IReadOnlyDictionary<Guid, PuzzleNoticeState> currentStates,
        IReadOnlyDictionary<Guid, LocalPuzzleInfo> localPuzzles,
        IEnumerable<VerifiedNotice> notices)
    {
        ArgumentNullException.ThrowIfNull(currentStates);
        ArgumentNullException.ThrowIfNull(localPuzzles);
        ArgumentNullException.ThrowIfNull(notices);

        var byPuzzle = notices
            .GroupBy(n => n.Notice.PuzzleId)
            .ToDictionary(g => g.Key, g => g
                .OrderBy(n => n.Notice.Sequence)
                .ThenByDescending(n => Severity(n.Notice.Action))
                .ThenBy(n => n.BlockHeight)
                .ThenBy(n => n.TransactionId, StringComparer.Ordinal)
                .ToList());

        var final = new Dictionary<Guid, PuzzleNoticeState>(currentStates);
        var decisions = new List<NoticeDecision>();
        var actions = new List<ContentAction>();
        var changes = new List<NoticeStateChange>();

        foreach (var puzzleId in byPuzzle.Keys.Union(currentStates.Keys).Order())
        {
            currentStates.TryGetValue(puzzleId, out var initial);
            localPuzzles.TryGetValue(puzzleId, out var local);
            var state = initial;
            VerifiedNotice? evidence = null;

            foreach (var n in byPuzzle.GetValueOrDefault(puzzleId) ?? [])
            {
                var outcome = Decide(state, n, local);
                decisions.Add(new NoticeDecision(n, outcome));
                if (outcome == NoticeOutcome.Applied)
                {
                    state = new PuzzleNoticeState(puzzleId, n.Notice.Sequence, n.Notice.Action, n.TransactionId, n.BlockHeight);
                    evidence = n;
                }
            }

            if (evidence is not null && state is not null)
            {
                final[puzzleId] = state;
                changes.Add(new NoticeStateChange(state, evidence));
            }

            if (local?.Source == LocalPuzzleSource.Personal)
            {
                continue;
            }

            var before = initial?.Availability ?? PuzzleAvailability.Active;
            var after = state?.Availability ?? PuzzleAvailability.Active;
            if (after != before)
            {
                actions.Add(new ContentAction(after switch
                {
                    PuzzleAvailability.Revoked => ContentActionKind.Revoke,
                    PuzzleAvailability.Retired => ContentActionKind.Retire,
                    _ => ContentActionKind.Reinstate,
                }, puzzleId));
            }
            else if (after == PuzzleAvailability.Revoked && local is { } l && (l.HasPackage || l.HasProgress))
            {
                actions.Add(new ContentAction(ContentActionKind.Revoke, puzzleId));
            }
        }

        return new ReconciliationPlan(decisions, actions, changes, final);
    }

    /// <summary>Restrictiveness used to break equal-sequence conflicts.</summary>
    public static int Severity(NoticeAction action) => action switch
    {
        NoticeAction.Revoke => 3,
        NoticeAction.Retire => 2,
        _ => 1,
    };

    private static NoticeOutcome Decide(PuzzleNoticeState? state, VerifiedNotice candidate, LocalPuzzleInfo? local)
    {
        var n = candidate.Notice;
        if (n.Action != NoticeAction.Revoke && local is { Source: not LocalPuzzleSource.Personal, HasPackage: true }
            && ((n.PackageSha256 is not null && local.Sha256 is not null && !string.Equals(n.PackageSha256, local.Sha256, StringComparison.Ordinal))
                || (n.PackageTransactionId is not null && local.TransactionId is not null
                    && !string.Equals(n.PackageTransactionId, local.TransactionId, StringComparison.Ordinal))))
        {
            return NoticeOutcome.TargetMismatch;
        }

        if (state is null || n.Sequence > state.Sequence)
        {
            return NoticeOutcome.Applied;
        }

        if (n.Sequence < state.Sequence)
        {
            return NoticeOutcome.Stale;
        }

        if (string.Equals(candidate.TransactionId, state.TransactionId, StringComparison.Ordinal))
        {
            return NoticeOutcome.Duplicate;
        }

        var cmp = Severity(n.Action).CompareTo(Severity(state.Action));
        return cmp > 0 ? NoticeOutcome.Applied : cmp == 0 ? NoticeOutcome.Duplicate : NoticeOutcome.ConflictLost;
    }
}
