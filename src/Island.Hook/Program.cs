using Island.Hook;

// An agent treats a failing hook as anything from a warning to a veto, so this program always exits 0,
// and without output unless the user made an explicit decision in Island.
try
{
    switch (args)
    {
        case ["claude" or "codex" or "gemini"]: Relay.Run(args[0]); break;
        case ["statusline", .. var rest]: StatusLine.Run(rest); break;
    }
}
catch { }
return 0;
