# Awais

## Step 1: probe Ente Auth

Open and unlock Ente Auth, then run this in PowerShell from the folder that holds the script:

```powershell
powershell -ExecutionPolicy Bypass -File .\probe-ente-auth.ps1
```

Digits are masked in the output. Add `-ShowCodes` to see the real codes.
The output contains account email addresses, so remove them before sharing it publicly.
