# Awais

## Step 1: probe Ente Auth

Open and unlock Ente Auth, then run this in PowerShell from the folder that holds the script:

```powershell
powershell -ExecutionPolicy Bypass -File .\probe-ente-auth.ps1
```

Digits are masked in the output. Add `-ShowCodes` to see the real codes.
The output contains account email addresses, so remove them before sharing it publicly.

## Step 2: get a code from Ente Auth

The app searches Ente Auth for the email, clicks the card and reads the copied code. Keep Ente Auth unlocked, with its search closed.

Build it:

```bash
dotnet publish src/OtpRelay.App -c Release -r win-x64 --self-contained -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true -o out
```

## Step 3: answer the WhatsApp group automatically

Run `OtpHelper-v0.4.exe`, fill in the names that may ask for codes and press **Start**. The first
time, it asks for permission to turn on WhatsApp's local debugging port, which is how it reads and
replies. While the port is on, other programs on the PC can read WhatsApp too. Settings are saved in
`settings.json` next to the program.

It checks the open "Awais OTP helper" chat every 5 seconds (adjustable) and answers
`@Article Valley Zoho <email>` with a quoted reply. Old messages and quoted replies are ignored.

The port is switched on for WhatsApp only, which needs administrator approval once. To turn it off,
run this as administrator and restart WhatsApp:

```powershell
reg delete "HKLM\SOFTWARE\Policies\Microsoft\Edge\WebView2\AdditionalBrowserArguments" /v WhatsApp.Root.exe /f /reg:64
```

### Who gets codes

| Who | Codes | Can approve others |
| --- | --- | --- |
| Super Admin | all | yes, one account for up to 48 hours |
| Admin | all | no |
| User | only the emails listed for them | no |
| Anyone else | none, they get the "not allowed" reply | no |

A Super Admin approves or removes someone with a new message (not a quoted reply), using the name
exactly as WhatsApp shows it. Approval covers only the account that person asked for and was
refused. To approve a different one, or after the app restarts, add the email.

```text
@Article Valley allow John Doe
@Article Valley allow John Doe 24h
@Article Valley allow John Doe abigail.ford@thesignage-inc.com
@Article Valley remove John Doe
```

The older probes can show what Windows sees if something does not work:

```powershell
dotnet test tests/OtpRelay.Tests
```

To connect WhatsApp Desktop, open a test group with dummy messages and run:

```powershell
powershell -ExecutionPolicy Bypass -File .\probe-whatsapp.ps1
```

Check `whatsapp-tree.txt` and remove private chats, names and numbers before sharing it.
