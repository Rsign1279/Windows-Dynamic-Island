using Island.Hook;

// An agent treats a failing hook as anything from a warning to a veto, so this program always exits 0,
// and without output unless the user made an explicit decision in Island.
try
{
    switch (args)
    {
        case ["claude" or "codex" or "gemini"]: Relay.Run(args[0]); break;
        case ["statusline", .. var rest]: StatusLine.Run(rest); break;
        // Claude Code before 2.1.140 drops the arguments. It must not see a broken pipe either.
        default: if (Console.IsInputRedirected) Relay.ReadInput(); break;
    }
}
catch { }
return 0;
