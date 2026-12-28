using System.Collections.Immutable;
using Avalonia.Collections;

namespace OnionHop.App.Apps;

/// <summary>Brings the lines of a list in the order of its rules.</summary>
internal static class RuleRows
{
    /// <param name="rows">What the list shows.</param>
    /// <param name="rules">What it has to show.</param>
    /// <param name="isOf">Whether this line stands for that rule.</param>
    /// <param name="make">A line for a new one.</param>
    /// <param name="look">What a line says.</param>
    public static void Show<TRow, TRule>(AvaloniaList<TRow> rows, ImmutableArray<TRule> rules, Func<TRow, TRule, bool> isOf, Func<TRule, RuleUi, TRow> make, Func<TRule, RuleUi> look)
        where TRow : RuleRow
    {
        foreach (var gone in rows.Where(row => !rules.Any(rule => isOf(row, rule))).ToList()) rows.Remove(gone);
        for (var i = 0; i < rules.Length; i++)
        {
            var ui = look(rules[i]);
            var place = rows.Index().Skip(i).Where(row => isOf(row.Item, rules[i])).Select(row => row.Index).DefaultIfEmpty(-1).First();
            if (place < 0)
            {
                rows.Insert(i, make(rules[i], ui));
                continue;
            }

            if (place != i) rows.Move(place, i);
            rows[i].Ui = ui;
        }
    }
}
