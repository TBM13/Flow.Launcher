## .NET Build & Test
- Always execute `dotnet` commands (`dotnet build`, `dotnet test`, `dotnet restore`) outside the sandbox (unsandboxed) so MSBuild Server and multi-node compilation work properly.

## Code Search (`rg`)
- Always pass an explicit path (e.g., `.` for the current directory) when running `rg`, because omitting a path causes `rg` to wait on standard input in non-interactive shells.