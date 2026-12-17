# Bagus Toolbox

Bagus Toolbox is a desktop app for the people who look after Bagus ERP servers. It checks a server, backs it up and restores it, moves it to a new server, reads its log, finds security problems, asks an AI model what it all means, runs known fixes and writes reports in PDF and Word. It works on this computer and on any server it can reach over SSH, and needs nothing installed on the server beyond what the [install scripts](deployment.md#install-scripts) put there.

The same work can be done on the command line with `bagus` (see [below](#on-the-command-line)), for scripts and for servers without a screen.

![Overview with the health score and findings](../images/toolbox-overview-en.png)

## Install

Download from the [latest release](https://github.com/DotNetVibeCoderz/Vibe_ERP/releases/latest). The program carries its own .NET; nothing else is needed.

| System | File | How |
| --- | --- | --- |
| Windows 10 and 11 | `bagus-toolbox-<version>-win-x64-setup.exe` | Run it. It installs for you alone without administrator rights; an administrator may choose all users. Remove it in *Settings > Apps*. A portable zip is there too. |
| Ubuntu, Debian | `bagus-toolbox_<version>_amd64.deb` (or `arm64`) | `sudo apt install ./bagus-toolbox_<version>_amd64.deb`. It appears in the menu; the command is `bagus-toolbox`. |
| Other Linux | `bagus-toolbox-<version>-linux-x64.tar.gz` (or `arm64`) | Unpack and run `./install.sh` (for you) or `sudo ./install.sh --system` (for everyone). `./install.sh --uninstall` removes it. |
| macOS 12 and later | `bagus-toolbox-<version>-osx-arm64.dmg` (Apple silicon) or `osx-x64` (Intel) | Open it and drag *Bagus Toolbox* to *Applications*. The app is not notarized: the first time, Control-click it and choose *Open*. |

`bagus-toolbox --version` prints the installed version.

## Servers

*This computer* is always there. Add others in **Servers** with an address, a user, and a password or a private key file.

- The first connection trusts the server's host key and keeps its SHA-256 fingerprint. A later connection to a server with another key is refused, as `ssh` does.
- Passwords, key passphrases and the AI key are stored encrypted (AES-GCM) in the toolbox's own database. The key of that encryption is protected by Windows (DPAPI) or kept in a file only your account can read.
- Bagus ERP installed by the install scripts is found by itself. For another layout, give the folder of the program and its settings file.
- Work that needs root (stopping the service, reading the settings, which hold the database password) runs with `sudo -n`: the user must be root or may use sudo without a password prompt. Windows servers are reached over OpenSSH with an administrator account.

Everything the toolbox keeps (servers, history, backups made, settings) is in `%APPDATA%\BagusToolbox` (Windows), `~/.config/BagusToolbox` (Linux) or `~/Library/Application Support/BagusToolbox` (macOS). `BAGUS_TOOLBOX_HOME` moves it elsewhere.

## Check

**Check now** reads the system, the service, the health endpoint, the settings and the log, and gives a score: 100 with nothing found, 25 less for each critical finding, 8 less for a warning and 1 less for a note.

| Area | What is looked at |
| --- | --- |
| Availability | Is the service running, does `/health/ready` answer and how fast, is the .NET runtime there |
| Capacity | Room on the data disk, memory, load |
| Security | Production mode, demo data, the first admin password left in the settings, plugin uploads, HTTPS, ports open to everyone, who can read the settings file, the certificate, SSH that allows root or passwords, refused sign-ins and SSH attacks in the log |
| Backup | No backup made by the toolbox, or the last one is old |
| Updates | A newer Bagus ERP or .NET runtime (asked from GitHub and Microsoft; *offline* leaves this out) |
| Log | Fatal errors, many errors, and bursts: an hour with far more warnings and errors than usual (more than the mean plus three standard deviations, and at least 10) |

**Logs** groups the log by message, with numbers, ids and quoted values taken out, so that the same problem shows once with how often it happened. It also counts refused sign-ins of Bagus ERP and failed SSH sign-ins per address.

![The log grouped by problem](../images/toolbox-logs-en.png)

## Fixes

A finding that the toolbox knows how to fix has a **Fix** button. It first shows what will be done; nothing changes until you choose **Run it**.

| Fix | What it does | Risk |
| --- | --- | --- |
| `restart-service` | Stops and starts the service | Low |
| `tighten-settings` | Settings file to mode 600, so other accounts cannot read the database password | Low |
| `remove-setup-password` | Takes the first admin password out of the settings; the account keeps its password | Low |
| `set-production` | `ASPNETCORE_ENVIRONMENT=Production`, then restarts | Medium |
| `bind-localhost` | Listens on 127.0.0.1 only, for a server behind a reverse proxy with HTTPS | Medium |
| `clean-logs` | Keeps the last 14 days of the system journal, the macOS log or Docker build data | Low |
| `update-runtime` | Installs the newest ASP.NET Core 10 runtime with Microsoft's script and restarts | Medium |
| `harden-ssh` | Root only with a key, no passwords. Offered only when this connection uses a key, so that you cannot lock yourself out; `sshd -t` checks the configuration before SSH reloads | High |

![Security findings and the fixes the toolbox knows](../images/toolbox-security-en.png)

## Ask AI

The toolbox uses [Microsoft.Extensions.AI](https://learn.microsoft.com/dotnet/ai/microsoft-extensions-ai) with any OpenAI-compatible service: OpenAI, Azure OpenAI, or a model on your own machine (Ollama, LM Studio). Give the address (empty for OpenAI), the model and the key.

**Analyze the last check** sends the findings, the readings and the grouped log, and gets back a summary, likely causes with their evidence, and what to do. Before anything is sent, passwords, keys, tokens, connection strings, e-mail addresses and long secrets are masked. The model may only point to fixes from the table above; anything else it names is dropped, and every fix still asks before it runs.

![Analysis by an AI model](../images/toolbox-ai-en.png)

## Backup and restore

A backup is one zip file with:

- the database: a copy of the SQLite file (taken with the service stopped), `pg_dump` for PostgreSQL (also inside Docker), or `BACKUP DATABASE` for SQL Server;
- the sign-in keys, so that people stay signed in and encrypted values stay readable;
- the files (attachments, plugins) and the settings;
- `manifest.json`, with the SHA-256 of each part.

With a password the file becomes `.bagusbackup`: AES-256 with a key derived by PBKDF2 (600,000 rounds) and an HMAC-SHA256 over everything, checked before anything is decrypted. A wrong password or a changed file is refused before any data is touched, and so is a part whose checksum does not match.

**Restore** puts the database, the keys and the files back and starts the service. The settings of the server stay; *also take over the business settings* brings the company settings of the backup along, but never addresses, ports or database connections.

![Backup and restore](../images/toolbox-backup-en.png)

## Move to a new server

**Move** sets up Bagus ERP on another server with the data of this one:

1. Back up this server, encrypted when you give a password.
2. Pack the program of the same version.
3. Install it on the new server with the install script for its system (Linux, macOS or Windows).
4. Restore the backup there, with the business settings.
5. Start it and check that `/health/ready` answers.

The database on the new server is the same kind as now, a new PostgreSQL installed by the script, or an existing database given by its connection string. With a public name, Linux gets HTTPS with Caddy. The old server keeps running until you switch it off.

**Only copy the data** brings the data of this server over another one that already runs Bagus ERP, for a standby or a test copy.

![Moving to a new server](../images/toolbox-move-en.png)

## Reports

**PDF report** and **Word report** write the last check: the score, the readings, every finding with its fix, the log summary and, when there is one, the AI analysis. **Reports** also shows what was done on the server and when.

## On the command line

`bagus` (the [CLI](developer-tools.md)) has the same commands, drawn with Spectre.Console. They need no running ERP and no API key. `--server` (`-s`) names a server added with `bagus server add`; without it they work on this computer.

```bash
bagus server add erp-jakarta --host 203.0.113.10 --user admin --key ~/.ssh/id_ed25519
bagus check -s erp-jakarta --report check.pdf      # exit code 2 when something critical was found
bagus logs -s erp-jakarta --hours 48
bagus backup -s erp-jakarta --encrypt -o backups   # password from BAGUS_BACKUP_PASSWORD or asked
bagus restore backups/bagus-backup-erp-jakarta-20261218-0200.bagusbackup -s erp-standby --yes
bagus move erp-baru -s erp-jakarta --database postgres --domain erp.example.com
bagus copy-data erp-standby -s erp-jakarta
bagus fix                                          # the list of fixes
bagus fix tighten-settings -s erp-jakarta --dry-run
bagus ai --model gpt-5-mini                        # key from BAGUS_AI_KEY or asked
bagus check -s erp-jakarta --ai --language id
```

Secrets come from `BAGUS_SSH_PASSWORD`, `BAGUS_SSH_PASSPHRASE`, `BAGUS_BACKUP_PASSWORD` and `BAGUS_AI_KEY`, or are asked without echo; they never go on the command line. A nightly backup is one line in cron or the Task Scheduler.
