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
          <CommandLine>cmd.exe /d /c for %D in (D E F G H I) do if exist %D:\powerlab.cmd call %D:\powerlab.cmd</CommandLine>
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
if exist C:\PowerLab exit /b 1
mkdir C:\PowerLab
for %%F in (old.msi new.msi lab.ps1) do copy /b "%~dp0%%F" C:\PowerLab\ >nul
powershell.exe -NoProfile -WindowStyle Hidden -File C:\PowerLab\lab.ps1 -Phase First
""", newline="\r\n")
