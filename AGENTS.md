# PPT Desktop Sync project conventions

- Target Windows 10 1809+ / Windows 11 using the OS-provided .NET Framework 4.7.2 (or later 4.x). Single AnyCPU WinExe, no embedded runtime or third-party runtime dependencies; release executable must be less than 5 MB.
- Build and run portable synchronization tests before publication. Verify Windows runtime behavior separately; never present cross-compilation as an actual Windows or SMB test.
- Sync is strictly source-read-only and never removes destination files because the source was deleted. Preserve unknown local files and local edits. Skip reparse points within monitored or destination folders, stage new files before atomic publication, retain cancellation and error handling.
- Store only program-specific SMB credentials in Windows Credential Manager, never passwords or actual user paths in Git, logs or command-line arguments. Do not disconnect unrelated SMB sessions.
- Each formal release is a unique version tag and GitHub Release with the EXE plus SHA-256 checksum. Commit source, tests, README and release notes. Never overwrite historical releases.
