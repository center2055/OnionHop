using OnionHop.Helper;

namespace OnionHop.Tests.Helper;

public sealed class ListSieveTests
{
    private static readonly string[] Lists = [.. Enumerable.Range(0, 40).Select(number => $"{number:00}")];

    [Theory]
    [InlineData]
    [InlineData("00")]
    [InlineData("39")]
    [InlineData("00", "01", "17", "39")]
    public async Task Exactly_the_bad_lists_are_found(params string[] bad)
    {
        var questions = 0;

        var found = await ListSieve.FindBadAsync(Lists, lists =>
        {
            questions++;
            return Task.FromResult(!lists.Intersect(bad).Any());
        });

        Assert.Equal(bad, found!.Order());

        // Each question starts a program. One by one there would be forty.
        Assert.True(questions <= 2 + bad.Length * 8, $"{questions} questions");
    }

    [Fact]
    public async Task All_lists_can_be_bad() => Assert.Equal(Lists, (await ListSieve.FindBadAsync(Lists, lists => Task.FromResult(lists.Count == 0)))!.Order());

    [Fact]
    public async Task Without_a_list_to_blame_there_is_no_answer()
    {
        Assert.Null(await ListSieve.FindBadAsync(Lists, _ => Task.FromResult(false)));
        Assert.Null(await ListSieve.FindBadAsync([], _ => Task.FromResult(false)));
    }
}
