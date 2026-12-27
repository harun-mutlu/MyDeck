# A button: puts the date on the clipboard, ready to paste.
#tr Bir düğme: tarihi panoya koyar, istediğin yere yapıştırırsın.
param([string]$Format = 'yyyy-MM-dd')
$ErrorActionPreference = 'Stop'

# If something goes wrong, throw. The tablet then says that it didn't work.
#tr Bir şey ters giderse throw ile bildir. O zaman tablet olmadığını söyler.
Set-Clipboard (Get-Date).ToString($Format)
