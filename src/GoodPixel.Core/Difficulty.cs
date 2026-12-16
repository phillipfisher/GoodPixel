namespace GoodPixel.Core;

public enum Difficulty
{
    Beginner = 0,
    Easy = 1,
    Medium = 2,
    Hard = 3,
    Expert = 4,
}

/// <summary>
/// Owner-approved v1 deterministic difficulty: derived from N playable pixels and K used colours, never stored.
/// Beginner N&lt;=256 and K&lt;=8; Easy N&lt;=1024 and K&lt;=15; Medium N&lt;=4096 and K&lt;=30; Hard N&lt;=16384 and K&lt;=50; else Expert.
/// </summary>
public static class DifficultyClassifier
{
    private static readonly (Difficulty Level, int MaxPixels, int MaxColors)[] Bands =
    [
        (Difficulty.Beginner, 256, 8),
        (Difficulty.Easy, 1024, 15),
        (Difficulty.Medium, 4096, 30),
        (Difficulty.Hard, 16384, 50),
    ];

    public static Difficulty Classify(int playablePixels, int usedColors)
    {
        foreach (var band in Bands)
        {
            if (playablePixels <= band.MaxPixels && usedColors <= band.MaxColors)
            {
                return band.Level;
            }
        }

        return Difficulty.Expert;
    }
}
