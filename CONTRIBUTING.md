# Contributing

Thank you for helping. Bug reports from real PCs are especially valuable: completed items of the [manual checklist](docs/TESTING.md#manual-checklist), with your Windows version and monitor setup, tell us more than anything else.

## Reporting a bug

Include what you did, what you expected and what happened. Attach a report from **Settings > Advanced > Save report** after reading it yourself.

## Changing code

1. Read [the architecture overview](docs/ARCHITECTURE.md). [Building](docs/BUILDING.md) and [testing](docs/TESTING.md) explain the commands.
2. Put decisions in `Desky.Core`, where they can be tested without Windows. `Desky.Windows` should only translate between Core and the operating system.
3. Add a test for behavior you change. Run the manual checklist items that your change touches and say so in the pull request.

## Rules that are not negotiable

- Never move, copy, overwrite or delete user files.
- Write the journal before changing the desktop folder, and leave a working desktop after every failure.
- Use documented Windows APIs. Don't inject code or send undocumented messages to Explorer. No shell extension that Explorer loads.
- No telemetry, identifiers, accounts, administrator rights or paid dependencies. The only network access is the [update check](docs/UPDATES.md), and it stays opt-in.
- Never read icon positions or view settings in the background: only at a switch, or when the user asks.
- No paths, file names or user names in the log.
- Don't claim that something works with Explorer because a test with a fake passed.

## License of contributions

Desky is source-available under the [Desky Source Available License](LICENSE), not open source. You may fork the repository to propose changes. You keep the copyright in your contribution and allow the project to use and license it as described in section 4 of the license. Please don't publish builds or derived projects.
