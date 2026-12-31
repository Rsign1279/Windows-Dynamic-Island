using System.Text;
using Island.Core.Usage;

namespace Island.Core.Tests.Usage;

public sealed class JsonLinesTests : IDisposable
{
    private readonly TempFolder _dir = new();
    public void Dispose() => _dir.Dispose();

    private static (List<string>, long) Forward(string path, long offset = 0)
    {
        var lines = new List<string>();
        long end = JsonLines.ReadFrom(path, offset, l => lines.Add(Encoding.UTF8.GetString(l.Span)), default);
        return (lines, end);
    }

    [Fact]
    public void Continues_after_the_last_complete_line()
    {
        var path = _dir.File("a.jsonl", "one\n\ntwo\npart");
        var (lines, offset) = Forward(path);
        Assert.Equal(["one", "two"], lines);
        Assert.Equal(9, offset);
        File.AppendAllText(path, "ial\nlast\n");
        (lines, offset) = Forward(path, offset);
        Assert.Equal(["partial", "last"], lines);
        Assert.Equal(new FileInfo(path).Length, offset);
    }

    [Fact]
    public void Half_a_surrogate_pair_reads_as_missing()
    {
        using var doc = System.Text.Json.JsonDocument.Parse("""{"a":"\ud800"}""");
        Assert.Null(doc.RootElement.Str("a"));
        Assert.Null(doc.RootElement.Time("a"));
    }

    [Fact]
    public void Starts_over_when_the_file_was_truncated()
    {
        var path = _dir.File("a.jsonl", "new\n");
        Assert.Equal(["new"], Forward(path, offset: 5000).Item1);
    }

    [Fact]
    public void Handles_lines_longer_than_the_buffer_in_both_directions()
    {
        var expected = new List<string>();
        var random = new Random(1);
        for (int i = 0; i < 60; i++) expected.Add($"{i}:" + new string((char)('a' + i % 26), random.Next(0, 200_000)));
        var path = _dir.File("a.jsonl", string.Join('\n', expected) + "\n");
        Assert.Equal(expected, Forward(path).Item1);

        var backwards = new List<string>();
        JsonLines.ReadBackwards(path, 100_000_000, l => { backwards.Add(Encoding.UTF8.GetString(l.Span)); return false; }, default);
        backwards.Reverse();
        Assert.Equal(expected, backwards);
    }

    [Fact]
    public void Skips_an_absurdly_long_line_and_keeps_the_next()
    {
        var path = _dir.File("a.jsonl", "first\n" + new string('x', 40 * 1024 * 1024) + "\nlast\n");
        var (lines, offset) = Forward(path);
        Assert.Equal(["first", "last"], lines);
        Assert.Equal(new FileInfo(path).Length, offset);
    }

    [Fact]
    public void Reading_backwards_stays_within_the_limit_and_drops_the_cut_line()
    {
        var path = _dir.File("a.jsonl", "early\n" + new string('x', 1000) + "\nlate\n");
        var lines = new List<string>();
        JsonLines.ReadBackwards(path, 100, l => { lines.Add(Encoding.UTF8.GetString(l.Span)); return false; }, default);
        Assert.Equal(["late"], lines);
    }

    [Fact]
    public void An_empty_file_has_no_lines()
    {
        var path = _dir.File("a.jsonl", "");
        Assert.Empty(Forward(path).Item1);
        JsonLines.ReadBackwards(path, 100, _ => throw new InvalidOperationException(), default);
    }
}
