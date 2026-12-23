# Local backup client

Copy `config.example.json` to a private `config.json` in the current working directory, fill in each database's credentials, the HTTPS endpoint base URL, and the same bearer token configured on the host. Run `backup-client.exe` without arguments to read that default file. You can optionally pass a different config path. The executable creates one folder per database, verifies the downloaded byte count, SHA-256, and gzip stream, and keeps the newest three `.sql.gz` files in each folder. Host cleanup is requested only after verification and local save.

Build for Windows with `go build -trimpath -ldflags="-s -w" -o backup-client.exe .`.

## Persian graphical manager

Build with the command below, then run `dist/BackupManager.exe`. Keep `dist/backup-client.exe` and a private copy of `config.example.json` named `config.json` beside it. The GUI edits that JSON file, lists local backups and their Jalali dates, opens the backup folder, and runs the backup client. Its database editor can generate a secure random token and copy it to the clipboard; use the same token as `BACKUP_API_TOKEN` in the host `.env` file. The GUI can create a daily or weekly Windows Task Scheduler entry at a chosen time. It runs only while the current Windows user is logged in and the computer is awake. The Windows x64 GUI is a self-contained single-file .NET app; the separate Go backup client must stay beside it.

Backup failures open a selectable details window with a **Copy error text** button. Operational errors and scheduled run results are appended as UTF-8 to `backup-manager.log` beside the GUI executable.
