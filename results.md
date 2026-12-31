| Scenario | Result | Seconds | Note |
|---|---|---|---|
| Launch | pass | 0.8 | integrity 0x2000, Explorer 0x3000 |
| Dormant pill is small, centered and passive | pass | 0.9 |  |
| Hover and home | pass | 7.1 |  |
| Settings | pass | 3.2 |  |
| Switches work with mouse and keyboard, and their page can be left at any moment | pass | 16.6 |  |
| Music from Microsoft Edge | pass | 9.7 |  |
| The island rests when the music app is gone | pass | 0.5 |  |
| Music appears without taking focus | pass | 2.3 |  |
| Music hover, expand and metadata | pass | 4.4 |  |
| Music buttons control the real session | pass | 5.4 |  |
| Rapid skipping ends on the right track | pass | 9.7 | ended on track 12 |
| Clicking elsewhere closes the panel | pass | 1.5 |  |
| A program that takes the front for a moment does not close the panel | pass | 7.4 |  |
| Agent activity is shown beside music | pass | 1.0 |  |
| Approval: review, then allow | pass | 6.1 | {"hookSpecificOutput":{"hookEventName":"PermissionRequest","decision":{"behavior":"allow"}}} |
| Approval: deny | pass | 5.4 |  |
| Approval while a panel is open: a pill, not an interruption | pass | 10.2 |  |
| Agent list | pass | 2.2 |  |
| Completion returns to music by itself | pass | 5.7 |  |
| Claude Code: connect in the settings | pass | 9.4 |  |
| Claude Code: allow a real request | pass | 6.8 | exit 0, command ran: True |
| Claude Code: deny a real request | pass | 5.8 | exit 0, command ran: False |
| Claude Code: disconnect | pass | 8.2 |  |
| Usage dashboard | pass | 6.1 |  |
| Clipboard history | pass | 5.3 |  |
| A panel that is reopened at once starts afresh | pass | 3.1 |  |
| No invisible area stays after closing | pass | 19.7 |  |
| Secrets are not recorded | pass | 2.7 |  |
| Launcher finds and starts an app | pass | 6.5 |  |
| Files dragged from File Explorer stay on the shelf | pass | 13.4 |  |
| Hides behind a fullscreen window and returns | pass | 0.7 |  |
| Works while the Start menu is open | pass | 6.8 |  |
| Starting it again opens it, ready to type | pass | 4.5 |  |
| High contrast gives the island an outline at once | pass | 14.4 |  |
| Follows Windows' animation setting while running | pass | 7.7 | closing takes 539 ms, 0 ms without animations, then 527 ms |
| Survives an Explorer restart | pass | 4.0 |  |
| Idle resource use | pass | 24.2 |  |
| Panels opened 40 times do not leak | pass | 28.7 |  |
| Quits cleanly and starts again with a damaged settings file | pass | 2.5 | integrity 0x2000, Explorer 0x3000 |
| A restart replaces the running instance | pass | 2.9 | integrity 0x2000, Explorer 0x3000 |
| Started behind a fullscreen window, it stays out of the way | pass | 3.1 | integrity 0x2000, Explorer 0x3000 |
| The relay lets agents continue when Island is closed | pass | 0.4 |  |
| No unhandled error in the whole run | pass | 2.5 | integrity 0x2000, Explorer 0x3000 |
