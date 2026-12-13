"""Create transient unattended media exclusively for this offline evaluation VM."""
import os
from pathlib import Path
import secrets
import xml.etree.ElementTree as ET

# This value is never logged, uploaded or used outside this disposable guest.
secret = "tR4!" + secrets.token_urlsafe(27)
common = 'processorArchitecture="amd64" publicKeyToken="31bf3856ad364e35" language="neutral" versionScope="nonSxS"'
language = """<InputLocale>en-US</InputLocale><SystemLocale>en-US</SystemLocale>
    <UILanguage>en-US</UILanguage><UserLocale>en-US</UserLocale>"""
xml = rf"""<?xml version="1.0" encoding="utf-8"?>
<unattend xmlns="urn:schemas-microsoft-com:unattend" xmlns:wcm="http://schemas.microsoft.com/WMIConfig/2002/State">
  <settings pass="windowsPE">
    <component name="Microsoft-Windows-International-Core-WinPE" {common}>
      <SetupUILanguage><UILanguage>en-US</UILanguage></SetupUILanguage>
      {language}
    </component>
    <component name="Microsoft-Windows-Setup" {common}>
      <DiskConfiguration>
        <Disk wcm:action="add">
          <DiskID>0</DiskID><WillWipeDisk>false</WillWipeDisk>
          <CreatePartitions><CreatePartition wcm:action="add">
            <Order>1</Order><Type>Primary</Type><Extend>true</Extend>
          </CreatePartition></CreatePartitions>
          <ModifyPartitions><ModifyPartition wcm:action="add">
            <Order>1</Order><PartitionID>1</PartitionID><Format>NTFS</Format>
            <Label>PowerLab</Label><Active>true</Active><Letter>C</Letter>
          </ModifyPartition></ModifyPartitions>
        </Disk>
        <WillShowUI>OnError</WillShowUI>
      </DiskConfiguration>
      <ImageInstall><OSImage>
        <InstallFrom><MetaData wcm:action="add"><Key>/IMAGE/INDEX</Key><Value>2</Value></MetaData></InstallFrom>
        <InstallTo><DiskID>0</DiskID><PartitionID>1</PartitionID></InstallTo>
        <WillShowUI>OnError</WillShowUI>
      </OSImage></ImageInstall>
      <UserData>
        <AcceptEula>true</AcceptEula><FullName>PowerLab</FullName><Organization>PowerLab</Organization>
      </UserData>
    </component>
  </settings>
  <settings pass="specialize">
    <component name="Microsoft-Windows-Shell-Setup" {common}>
      <ComputerName>DIIISPL-LAB</ComputerName><TimeZone>UTC</TimeZone>
    </component>
  </settings>
  <settings pass="oobeSystem">
    <component name="Microsoft-Windows-International-Core" {common}>{language}</component>
    <component name="Microsoft-Windows-Shell-Setup" {common}>
      <UserAccounts><AdministratorPassword><Value>{secret}</Value><PlainText>true</PlainText></AdministratorPassword></UserAccounts>
      <AutoLogon>
        <Password><Value>{secret}</Value><PlainText>true</PlainText></Password>
        <Enabled>true</Enabled><LogonCount>3</LogonCount><Username>Administrator</Username>
      </AutoLogon>
      <OOBE><HideEULAPage>true</HideEULAPage><HideWirelessSetupInOOBE>true</HideWirelessSetupInOOBE><ProtectYourPC>1</ProtectYourPC></OOBE>
      <FirstLogonCommands>
        <SynchronousCommand wcm:action="add">
          <Order>1</Order>
          <CommandLine>cmd.exe /d /c "if exist D:\powerlab.cmd call D:\powerlab.cmd &amp; if exist E:\powerlab.cmd call E:\powerlab.cmd &amp; if exist F:\powerlab.cmd call F:\powerlab.cmd &amp; if exist G:\powerlab.cmd call G:\powerlab.cmd"</CommandLine>
          <Description>Run offline MSI lab</Description>
        </SynchronousCommand>
      </FirstLogonCommands>
    </component>
  </settings>
</unattend>
"""
ET.fromstring(xml)
os.umask(0o077)
media = Path("seed")
(media / "Autounattend.xml").write_text(xml, encoding="utf-8")
(media / "powerlab.cmd").write_text(r"""@echo off
if /I not "%COMPUTERNAME%"=="DIIISPL-LAB" exit /b 1
if not exist C:\PowerLab mkdir C:\PowerLab
if exist C:\PowerLab\started.txt exit /b 1
echo entered>C:\PowerLab\started.txt
copy /b "%~dp0DIIISPL.exe" C:\PowerLab\candidate.exe >nul
copy /b "%~dp0old.msi" C:\PowerLab\old.msi >nul
copy /b "%~dp0new.msi" C:\PowerLab\new.msi >nul
copy /b "%~dp0lab.ps1" C:\PowerLab\lab.ps1 >nul
copy /b "%~dp0observe.cmd" C:\PowerLab\observe.cmd >nul
cd /d C:\PowerLab
echo LAB LAUNCH>COM1
powershell.exe -NoProfile -File C:\PowerLab\lab.ps1 -Phase First >C:\PowerLab\first.txt 2>&1
echo LAB STOP first rc=%ERRORLEVEL%>COM1
""", newline="\r\n")
(media / "observe.cmd").write_text(r"""@echo off
if /I not "%COMPUTERNAME%"=="DIIISPL-LAB" exit /b 1
if not exist C:\PowerLab\before.json exit /b 1
if exist C:\PowerLab\observing.txt exit /b 1
echo entered>C:\PowerLab\observing.txt
echo LAB OBSERVE>COM1
start "" /b powershell.exe -NoProfile -File C:\PowerLab\lab.ps1 -Phase After >C:\PowerLab\after.txt 2>&1

""", newline="\r\n")
