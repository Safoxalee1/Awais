# Lists how Windows UI Automation sees the open WhatsApp chat.
# Open a TEST group with dummy messages before running this.
# The output is saved to whatsapp-tree.txt next to this script.
param([string]$WindowTitle = "WhatsApp")

Add-Type -AssemblyName UIAutomationClient
Add-Type -AssemblyName UIAutomationTypes

$proc = Get-Process | Where-Object { $_.MainWindowTitle -eq $WindowTitle } | Select-Object -First 1
if (-not $proc) {
    Write-Host "No window titled '$WindowTitle' found. Open WhatsApp Desktop and run this again."
    exit 1
}

$window = [System.Windows.Automation.AutomationElement]::FromHandle($proc.MainWindowHandle)
$walker = [System.Windows.Automation.TreeWalker]::RawViewWalker
$script:lines = New-Object System.Collections.Generic.List[string]

function Add-Element($element, $depth) {
    try {
        $info = $element.Current
        $type = $info.ControlType.ProgrammaticName -replace "ControlType\.", ""
        $name = $info.Name -replace "\r?\n", " | "
        $script:lines.Add((" " * $depth) + "[$type] id=$($info.AutomationId) name=$name")
        $child = $walker.GetFirstChild($element)
        while ($child) {
            Add-Element $child ($depth + 1)
            $child = $walker.GetNextSibling($child)
        }
    } catch {
        # The element disappeared while we were reading it.
    }
}

# The first pass wakes up the accessibility tree; the second one is saved.
Add-Element $window 0
Start-Sleep -Seconds 2
$script:lines.Clear()
Add-Element $window 0

$path = Join-Path $PSScriptRoot "whatsapp-tree.txt"
$script:lines | Set-Content -Path $path -Encoding UTF8
Write-Host "Saved $($script:lines.Count) elements to $path"
