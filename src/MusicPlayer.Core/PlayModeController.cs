namespace MusicPlayer.Core;

/// <summary>
/// Pure next/previous resolution. No audio device, no UI, fully testable.
/// </summary>
public static class PlayModeController
{
    public static string? ResolveNext(
        IReadOnlyList<string> ids,
        string? current,
        PlayMode mode,
        bool userTriggered,
        Func<string, bool>? isPlayable = null,
        Random? random = null)
    {
        List<string> playable = BuildPlayableList(ids, isPlayable);
        if (playable.Count == 0)
        {
            return null;
        }

        int index = IndexOf(playable, current);
        if (index < 0)
        {
            return playable[0];
        }

        switch (mode)
        {
            case PlayMode.RepeatOne:
                // Natural end repeats the same track; a manual Next leaves it.
                return !userTriggered
                    ? playable[index]
                    : (index + 1 < playable.Count ? playable[index + 1] : null);

            case PlayMode.RepeatAll:
                return playable[(index + 1) % playable.Count];

            case PlayMode.Shuffle:
                var candidates = playable
                    .Where((_, i) => i != index)
                    .ToList();
                if (candidates.Count == 0)
                {
                    return userTriggered ? playable[index] : null;
                }

                Random rng = random ?? Random.Shared;
                return candidates[rng.Next(candidates.Count)];

            case PlayMode.Sequential:
            default:
                return index + 1 < playable.Count ? playable[index + 1] : null;
        }
    }

    public static string? ResolvePrevious(
        IReadOnlyList<string> ids,
        string? current,
        PlayMode mode,
        Func<string, bool>? isPlayable = null)
    {
        List<string> playable = BuildPlayableList(ids, isPlayable);
        if (playable.Count == 0)
        {
            return null;
        }

        int index = IndexOf(playable, current);
        if (index < 0)
        {
            return playable[0];
        }

        if (index > 0)
        {
            return playable[index - 1];
        }

        return mode == PlayMode.Sequential ? null : playable[playable.Count - 1];
    }

    private static List<string> BuildPlayableList(IReadOnlyList<string> ids, Func<string, bool>? isPlayable)
    {
        var result = new List<string>();
        if (ids == null)
        {
            return result;
        }

        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (string id in ids)
        {
            if (string.IsNullOrEmpty(id) || !seen.Add(id))
            {
                continue;
            }

            if (isPlayable != null && !isPlayable(id))
            {
                continue;
            }

            result.Add(id);
        }

        return result;
    }

    private static int IndexOf(IReadOnlyList<string> ids, string? current)
    {
        if (string.IsNullOrEmpty(current))
        {
            return -1;
        }

        for (int i = 0; i < ids.Count; i++)
        {
            if (string.Equals(ids[i], current, StringComparison.OrdinalIgnoreCase))
            {
                return i;
            }
        }

        return -1;
    }
}
