# NetWatchr

A Windows app for running and watching the networked games of Odd Acre Studios while they are being built:
start a server and clients, see every connection, round trip and tick in one window, change settings and
diagnostics live, and record each session so it can be read later. It replaces a handful of terminal windows
and launch scripts.

Status: **M3** (the live view, and the launcher: build a game, start a server and clients, tile their windows, stop and
restart them cleanly). Live controls come next; see
[`Docs/workplan.md`](Docs/workplan.md).

## Install

Download `NetWatchr-win-Setup.exe` from the latest [release](https://github.com/Odd-Acre-Studios/NetWatchr/releases).
It installs per user (no administrator rights) and updates itself from this repository's releases.

## Build

Needs the .NET 10 SDK.

```bash
dotnet build NetWatchr.slnx
dotnet test --solution NetWatchr.slnx
dotnet run --project Src/NetWatchr.App
dotnet run --project Src/NetWatchr.Cli -- version
```

## Privacy

NetWatchr talks only to game processes on the same machine (localhost). Its logs mask user folders, email
addresses and private network addresses. This repository is public: a gitleaks scan runs before every commit
and over the whole history in CI.

## License

MIT, copyright Odd Acre Studios. See [LICENSE](LICENSE).
