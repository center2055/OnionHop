namespace OnionHop.Helper;

/// <summary>
/// Finds the site lists with which the tunnel program refuses its configuration (#68). It never says which one it is, and
/// a list that is good by itself can be wrong together with others, so it is asked about the whole file each time.
/// </summary>
internal static class ListSieve
{
    /// <summary>Null: the configuration is refused without any list, so no list is the reason.</summary>
    /// <param name="lists">In the order of their worth: of two that do not fit together the later one is left out.</param>
    /// <param name="passes">Whether the tunnel program takes the configuration with only these lists.</param>
    public static async Task<IReadOnlyList<string>?> FindBadAsync(IReadOnlyList<string> lists, Func<IReadOnlyList<string>, Task<bool>> passes)
    {
        if (await passes(lists).ConfigureAwait(false)) return [];
        if (lists.Count == 0 || !await passes([]).ConfigureAwait(false)) return null;

        var (left, bad) = (lists.ToList(), new List<string>());
        do
        {
            // The shortest beginning of the row that is refused ends with a bad list.
            var (good, refused) = (0, left.Count);
            while (refused - good > 1)
            {
                var middle = (good + refused) / 2;
                if (await passes(left[..middle]).ConfigureAwait(false)) good = middle;
                else refused = middle;
            }

            bad.Add(left[refused - 1]);
            left.RemoveAt(refused - 1);
        }
        while (left.Count > 0 && !await passes(left).ConfigureAwait(false));

        return bad;
    }
}
