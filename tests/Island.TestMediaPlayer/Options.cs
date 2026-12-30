namespace Island.TestMediaPlayer;

internal sealed record Options(int Tracks, bool Rapid, bool Tone, bool Gap, double TrackSeconds, double ExitAfterSeconds)
{
    public const string Help = """
        ISLAND TEST MEDIA PLAYER - a test tool, not part of the product.
        Publishes a real Windows media session with generated tracks and artwork, and reacts to media keys.

          --tracks N        number of tracks (default 5)
          --rapid           run through all tracks once, 60 ms apart, then stay on the last
          --gap             clear the title for 150 ms between tracks, as some players do
          --tone            play a quiet generated tone; without it the session is silent
          --length SECONDS  length of each track (default 180)
          --exit-after S    quit after this many seconds

        Standard input accepts: next, previous, play, pause, rapid, exit
        """;

    public static Options? Parse(string[] args)
    {
        var o = new Options(5, false, false, false, 180, 0);
        for (var i = 0; i < args.Length; i++)
        {
            double Number() => ++i < args.Length && double.TryParse(args[i], System.Globalization.CultureInfo.InvariantCulture, out var n) ? n : double.NaN;
            switch (args[i])
            {
                case "--tracks": o = o with { Tracks = (int)Number() }; break;
                case "--length": o = o with { TrackSeconds = Number() }; break;
                case "--exit-after": o = o with { ExitAfterSeconds = Number() }; break;
                case "--rapid": o = o with { Rapid = true }; break;
                case "--gap": o = o with { Gap = true }; break;
                case "--tone": o = o with { Tone = true }; break;
                default: return null;
            }
        }
        return o.Tracks is >= 1 and <= 1000 && o.TrackSeconds is >= 1 and <= 36_000 && o.ExitAfterSeconds is >= 0 and <= 86_400 ? o : null;
    }
}
