| Scenario | Result | Seconds | Note |
|---|---|---|---|
| Launch | pass | 1.0 | integrity 0x2000, Explorer 0x3000 |
| Dormant pill is small, centered and passive | pass | 1.6 |  |
| Hover and home | pass | 7.9 |  |
| Settings | pass | 4.1 |  |
| Switches work with mouse and keyboard, and their page can be left at any moment | pass | 17.2 |  |
| Music from Microsoft Edge | pass | 9.6 |  |
| The island rests when the music app is gone | pass | 0.5 |  |
| Music appears without taking focus | pass | 2.2 |  |
| Music hover, expand and metadata | pass | 4.6 |  |
| Music buttons control the real session | pass | 5.5 |  |
| Rapid skipping ends on the right track | pass | 9.7 | ended on track 12 |
| Clicking elsewhere closes the panel | pass | 2.4 |  |
| A program that takes the front for a moment does not close the panel | pass | 7.5 |  |
| Agent activity is shown beside music | pass | 1.0 |  |
| Approval: review, then allow | pass | 7.1 | {"hookSpecificOutput":{"hookEventName":"PermissionRequest","decision":{"behavior":"allow"}}} |
| Approval: deny | pass | 5.6 |  |
| Approval while a panel is open: a pill, not an interruption | pass | 11.2 |  |
| Agent list | pass | 3.2 |  |
| Completion returns to music by itself | pass | 5.7 |  |
| Claude Code: connect in the settings | pass | 10.1 |  |
| Claude Code: allow a real request | pass | 7.0 | exit 0, command ran: True |
| Claude Code: deny a real request | pass | 5.9 | exit 0, command ran: False |
| Claude Code: disconnect | pass | 9.5 |  |
| Usage dashboard | pass | 7.0 |  |
| Clipboard history | pass | 5.5 |  |
| A panel that is reopened at once starts afresh | pass | 3.1 |  |
| No invisible area stays after closing | pass | 20.1 |  |
| Secrets are not recorded | pass | 3.5 |  |
| Launcher finds and starts an app | pass | 7.6 |  |
| Files dragged from File Explorer stay on the shelf | pass | 12.7 |  |
| Hides behind a fullscreen window and returns | pass | 0.8 |  |
| Works while the Start menu is open | pass | 7.2 |  |
| Starting it again opens it, ready to type | pass | 5.5 |  |
| High contrast gives the island an outline at once | pass | 15.5 |  |
| Follows Windows' animation setting while running | pass | 9.6 | closing takes 511 ms, 0 ms without animations, then 568 ms |
| Survives an Explorer restart | pass | 4.0 |  |
| Idle resource use | pass | 24.3 |  |
| Panels opened 40 times do not leak | pass | 28.8 |  |
| Quits cleanly and starts again with a damaged settings file | pass | 2.3 | integrity 0x2000, Explorer 0x3000 |
| A restart replaces the running instance | pass | 2.6 | integrity 0x2000, Explorer 0x3000 |
| Started behind a fullscreen window, it stays out of the way | pass | 3.0 | integrity 0x2000, Explorer 0x3000 |
| The relay lets agents continue when Island is closed | pass | 0.1 |  |
| No unhandled error in the whole run | pass | 2.4 | integrity 0x2000, Explorer 0x3000 |
