# Awais

## Step 1: probe Ente Auth

Open and unlock Ente Auth, then run this in PowerShell from the folder that holds the script:

```powershell
powershell -ExecutionPolicy Bypass -File .\probe-ente-auth.ps1
```

Digits are masked in the output. Add `-ShowCodes` to see the real codes.
The output contains account email addresses, so remove them before sharing it publicly.

## Step 2: get a code from Ente Auth

Run `OtpRelay.exe`, type a full email address, and it searches Ente Auth, clicks the card and
copies a ready reply to the clipboard. Keep Ente Auth unlocked, with its search closed.

Build it:

```bash
dotnet publish src/OtpRelay.App -c Release -r win-x64 --self-contained -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true -o out
```

## Step 3: WhatsApp (not connected yet)

A group message `@Article Valley Zoho <email>` from an authorized saved name gets a reply.
The logic is in `src/OtpRelay.Core`; reading and sending in WhatsApp is still to do.

```powershell
dotnet test tests/OtpRelay.Tests
```

To connect WhatsApp Desktop, open a test group with dummy messages and run:

```powershell
powershell -ExecutionPolicy Bypass -File .\probe-whatsapp.ps1
```

Check `whatsapp-tree.txt` and remove private chats, names and numbers before sharing it.
