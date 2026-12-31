# Awais

## Step 1: probe Ente Auth

Open and unlock Ente Auth, then run this in PowerShell from the folder that holds the script:

```powershell
powershell -ExecutionPolicy Bypass -File .\probe-ente-auth.ps1
```

Digits are masked in the output. Add `-ShowCodes` to see the real codes.
The output contains account email addresses, so remove them before sharing it publicly.

## Step 2: relay logic

A member of the WhatsApp group sends `otp <email or name before @>`. The app replies only if the
sender's saved contact name is on the authorized list. It ignores messages that were already in
the chat when it started.

`src/OtpRelay.Core` holds this logic. It is not yet connected to Ente Auth or WhatsApp.

```powershell
dotnet test tests/OtpRelay.Tests
```

To connect WhatsApp Desktop, open a test group with dummy messages and run:

```powershell
powershell -ExecutionPolicy Bypass -File .\probe-whatsapp.ps1
```

Check `whatsapp-tree.txt` and remove private chats, names and numbers before sharing it.
