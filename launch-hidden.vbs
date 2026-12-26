' launch-hidden.vbs
' Start monitor.ps1 in a completely hidden window (no console / Windows Terminal popup).
' Windows Terminal (when set as the default terminal app) ignores "-WindowStyle Hidden",
' so the scheduled task and the Run key both go through this launcher instead.
Option Explicit

Dim fso, sh, dir, cmd
Set fso = CreateObject("Scripting.FileSystemObject")
Set sh = CreateObject("WScript.Shell")

dir = fso.GetParentFolderName(WScript.ScriptFullName)
cmd = "powershell.exe -NoProfile -ExecutionPolicy Bypass -WindowStyle Hidden" & _
      " -File """ & dir & "\monitor.ps1""" & _
      " -ConfigPath """ & dir & "\config.json"""

' 0 = hidden, False = do not wait for the monitor to exit
sh.Run cmd, 0, False
