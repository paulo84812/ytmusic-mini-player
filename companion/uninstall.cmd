@echo off
reg delete "HKCU\Software\Google\Chrome\NativeMessagingHosts\com.ytmusic.miniplayer" /f
echo The floating player window is disconnected from Chrome.
pause
