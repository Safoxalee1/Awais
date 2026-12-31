# Step 1: check whether Windows UI Automation can read the text in Ente Auth.
# Digits are shown as # unless you pass -ShowCodes.
param(
    [string]$WindowTitle = "Ente Auth",
    [switch]$ShowCodes
)

Add-Type -AssemblyName UIAutomationClient
Add-Type -AssemblyName UIAutomationTypes

$proc = Get-Process | Where-Object { $_.MainWindowTitle -eq $WindowTitle } | Select-Object -First 1
if (-not $proc) {
    Write-Host "No window titled '$WindowTitle' found. Open Ente Auth, unlock it, and run this again."
    exit 1
}

$window = [System.Windows.Automation.AutomationElement]::FromHandle($proc.MainWindowHandle)

# Ente Auth is a Flutter app. Flutter builds its accessibility tree only after
# something asks for it, so the first pass can come back almost empty.
$texts = @()
foreach ($attempt in 1..5) {
    $all = $window.FindAll(
        [System.Windows.Automation.TreeScope]::Descendants,
        [System.Windows.Automation.Condition]::TrueCondition)

    $texts = @(foreach ($element in $all) {
        try {
            $name = $element.Current.Name
            if ($name) {
                $type = $element.Current.ControlType.ProgrammaticName -replace "ControlType\.", ""
                "[$type] " + ($name -replace "\r?\n", " | ")
            }
        } catch {
            # The element disappeared while we were reading it.
        }
    })

    if (@($texts -match "\d{3} ?\d{3}").Count -gt 0) { break }
    Start-Sleep -Seconds 1
}

$codeLines = @($texts -match "\d{3} ?\d{3}").Count

if (-not $ShowCodes) { $texts = $texts -replace "\d", "#" }
$texts | ForEach-Object { Write-Host $_ }

Write-Host ""
Write-Host "Text elements found: $($texts.Count)"
Write-Host "Elements containing a 6-digit code: $codeLines"
