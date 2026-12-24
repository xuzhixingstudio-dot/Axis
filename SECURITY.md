# Axis (执一) security and hardware safety

## Report privately

Use **Security → Report a vulnerability** in the [Axis repository](https://github.com/xuzhixingstudio-dot/Axis). Choose a private advisory and include the revision, Windows build, privilege level, device family, impact and the smallest safe reproduction. If private reporting is unavailable, ask a maintainer for a private contact channel without posting details. Keep sensitive reports out of issues, public logs and PRs. Only the current development line is maintained during preview.

Avoid serial numbers, local paths, login identities, network addresses, raw hardware captures and secrets. Stop if testing could change firmware, interrupt cooling or affect another session. A maintainer should confirm the affected versions, coordinate a fix and agree on disclosure timing with the reporter.

## Trust boundaries

- Run Host and SessionAgent as a standard user. Desktop interaction, display and audio belong in the interactive session. Session 0 is reserved for the optional privileged daemon. Its agent and UI named pipes have different roles. Treat a session switch as revocation.
- Keep service binaries under protected Program Files. The installer checks owner, ACLs, links, matching service identity and pinned hardware components. A hash verifies expected bytes. Check the publisher separately. Local builds may be unsigned.
- Obtain the signed PawnIO driver independently. A valid signature does not make every hardware operation safe. No arbitrary register writes or third-party commands from packs. The JSON user directory is untrusted and supplies discovery metadata only.
- Never access 0451:ACE1, 3679:0001 or 18D1:D002. No firmware, BIOS, VBIOS, OTA, flash or bootloader operations. No WinRing0, MsIo, NTIOLib, simulated inputs or injected game overlays.
- Read before applying a setting and verify afterward. On a mismatch stop, show the requested and observed values, and require an explicit retry. Never set a pump to zero. Return cooling to automatic on request, after 3 seconds of stale telemetry, before sleep and on exit. Revert unconfirmed display changes within 15 seconds. Keep device release available.

If recovery fails, stop further tuning, restore automatic control through the supported hardware controls and report the condition privately. Do not force-kill a daemon controlling cooling.
