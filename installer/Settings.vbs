' Opens the Gemini hub driver's settings window without a command window.
On Error Resume Next
Dim s
Set s = CreateObject("ASCOM.GeminiHubAdv3.Switch")
If Err.Number <> 0 Then
  MsgBox "The Gemini hub driver is not registered. Reinstall the driver (GeminiHubAdv3_Setup.exe)." & vbCrLf & Err.Description, vbExclamation, "Gemini Hub"
Else
  s.SetupDialog
  If Err.Number <> 0 Then MsgBox "Setup failed: " & Err.Description, vbExclamation, "Gemini Hub"
End If
