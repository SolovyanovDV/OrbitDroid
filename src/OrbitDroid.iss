#ifndef Payload
  #define Payload "OrbitDroid.exe"
#endif

[Setup]
AppId=OrbitDroid.Personal
AppName=OrbitDroid
AppVersion=1.7.1
AppVerName=OrbitDroid 1.7.1
VersionInfoVersion=1.7.1.0
VersionInfoDescription=Установка OrbitDroid
VersionInfoProductName=OrbitDroid
DefaultDirName={localappdata}\Programs\OrbitDroid
DefaultGroupName=OrbitDroid
PrivilegesRequired=lowest
ArchitecturesAllowed=x64os
ArchitecturesInstallIn64BitMode=x64os
MinVersion=10.0.17763
UninstallDisplayName=OrbitDroid
UninstallDisplayIcon={app}\OrbitDroid.exe
Uninstallable=yes
DisableDirPage=auto
DisableProgramGroupPage=yes
DisableWelcomePage=no
WizardStyle=modern dynamic
WizardSizePercent=110
SetupIconFile=orbit.ico
Compression=lzma2
SolidCompression=yes
AllowUNCPath=no
AllowRootDirectory=no
UsePreviousAppDir=yes
CloseApplications=no
RestartApplications=no
SetupMutex=Local\OrbitDroid-Setup-15
OutputDir=dist
OutputBaseFilename=OrbitDroid-Setup

[Languages]
Name: "ru"; MessagesFile: "compiler:Languages\Russian.isl"

[Messages]
WelcomeLabel1=Установка OrbitDroid
WelcomeLabel2=Запускайте приложения Android в отдельных окнах Windows из меню «Пуск», с рабочего стола и с панели задач.%n%nМастер установит OrbitDroid для текущего пользователя. Если Android уже настроен, вы сможете использовать свои приложения и данные.%n%nСохраните изменения и выключите Android в OrbitDroid перед установкой.
SelectDirDesc=Куда установить OrbitDroid?
SelectDirLabel3=Выберите отдельную папку, доступную для записи. Для новой среды Android понадобится 14 ГБ свободного места.
FinishedLabel=OrbitDroid установлен. Откройте библиотеку через меню «Пуск». Крестик сворачивает окно в трей рядом с часами.
UninstalledAll=Программа %1 удалена. Если вы сохранили данные Android, их можно подключить при повторной установке.

[Tasks]
Name: "desktop"; Description: "Создать ярлык OrbitDroid на рабочем столе"; GroupDescription: "Ярлыки"

[Files]
Source: "{#Payload}"; DestDir: "{app}"; DestName: "OrbitDroid.exe"; Flags: ignoreversion
Source: "..\LICENSE"; DestDir: "{app}"; DestName: "OrbitDroid-LICENSE.txt"; Flags: ignoreversion
Source: "Notices.txt"; DestDir: "{app}"; DestName: "OrbitDroid-NOTICES.txt"; Flags: ignoreversion
Source: "Local.profile"; DestDir: "{app}"; DestName: "OrbitDroid.install"; Flags: ignoreversion; Check: LocalProfile
Source: "Existing.profile"; DestDir: "{app}"; DestName: "OrbitDroid.install"; Flags: ignoreversion; Check: not LocalProfile

[Run]
Filename: "{app}\OrbitDroid.exe"; Description: "Запустить OrbitDroid"; Flags: postinstall nowait skipifsilent

[Code]
var
  Profile: TInputOptionWizardPage;
  Existing, Upgrading: Boolean;
  LegacyDir: String;

function InUse: Boolean;
begin
  Result := CheckForMutexes('Local\OrbitDroid-Launcher-v1,Local\OrbitDroid-WindowMonitor,Local\OrbitDroid-StartMonitor,Local\OrbitDroid-Device-35');
end;

function CloseMessage: String;
begin
  Result := 'Сохраните изменения в Android. В OrbitDroid нажмите «Выключить Android» и закройте библиотеку.' + #13#10#13#10 + 'Если OrbitDroid работает в трее, нажмите его значок правой кнопкой и выберите «Выйти из OrbitDroid». Подождите несколько секунд и повторите попытку.';
end;

procedure InitializeWizard;
begin
  LegacyDir := ExpandConstant('{localappdata}\OrbitDroid');
  Existing := FileExists(LegacyDir + '\home\avd\OrbitDroid_35.ini') or
              FileExists(LegacyDir + '\.orbitdroid-profile') or FileExists(LegacyDir + '\library.tsv');
  Upgrading := GetPreviousData('Profile', '') <> '';
  Profile := CreateInputOptionPage(wpSelectDir, 'Среда Android', 'Какие данные использовать?',
    'Найдена среда OrbitDroid.' + #13#10 + LegacyDir + #13#10#13#10 +
    'При создании новой среды прежние данные останутся в этой папке. Для новой среды понадобится загрузить около 2,24 ГБ при первом запуске.', True, False);
  Profile.Add('Использовать существующий Android и установленные приложения');
  Profile.Add('Использовать AndroidData в выбранной папке установки');
  if GetPreviousData('Profile', '') = 'shared' then
    Profile.SelectedValueIndex := 0
  else if Existing and not Upgrading then
    Profile.SelectedValueIndex := 0
  else Profile.SelectedValueIndex := 1;
end;

function LocalProfile: Boolean;
begin
  Result := Profile.SelectedValueIndex = 1;
end;

function ShouldSkipPage(PageID: Integer): Boolean;
begin
  Result := (PageID = Profile.ID) and (Upgrading or not Existing);
end;

procedure RegisterPreviousData(PreviousDataKey: Integer);
begin
  if LocalProfile then SetPreviousData(PreviousDataKey, 'Profile', 'local')
  else SetPreviousData(PreviousDataKey, 'Profile', 'shared');
end;

function UpdateReadyMemo(Space, NewLine, MemoUserInfoInfo, MemoDirInfo, MemoTypeInfo,
  MemoComponentsInfo, MemoGroupInfo, MemoTasksInfo: String): String;
var DataPath: String;
begin
  if LocalProfile then DataPath := AddBackslash(WizardDirValue) + 'AndroidData'
    else DataPath := LegacyDir;
  Result := MemoDirInfo + NewLine + NewLine + 'Приложения и данные Android' +
    NewLine + Space + DataPath + NewLine + NewLine + MemoTasksInfo;
end;

function PrepareToInstall(var NeedsRestart: Boolean): String;
var
  Folder, Data: String;
  Free, Total: Int64;
  FindRec: TFindRec;
begin
  Result := '';
  if InUse then begin Result := CloseMessage; exit; end;
  Folder := RemoveBackslashUnlessRoot(ExpandFileName(WizardDirValue));
  Data := AddBackslash(Folder) + 'AndroidData';
  if Pos(Uppercase(AddBackslash(LegacyDir)), Uppercase(AddBackslash(Folder))) = 1 then begin
    Result := 'Это папка данных Android. Выберите другую папку для установки программы.'; exit;
  end;
  if Length(Folder) > 125 then begin
    Result := 'Укажите более короткий путь, чтобы в него поместились файлы Android SDK.'; exit;
  end;
  if DirExists(Folder) and not Upgrading then begin
    if FindFirst(AddBackslash(Folder) + '*', FindRec) then begin
      try
        repeat
          if (FindRec.Name <> '.') and (FindRec.Name <> '..') and
             not ((Uppercase(FindRec.Name) = 'ANDROIDDATA') and FileExists(Data + '\.orbitdroid-profile')) then
            Result := 'Выберите пустую папку или создайте новую папку OrbitDroid. Существующие файлы останутся на месте.';
        until not FindNext(FindRec);
      finally
        FindClose(FindRec);
      end;
    end;
  end;
  if (Result = '') and LocalProfile and not FileExists(Data + '\home\avd\OrbitDroid_35.ini') then
    if GetSpaceOnDisk64(AddBackslash(ExtractFileDrive(Folder)), Free, Total) and (Free < 15032385536) then
      Result := 'Для новой среды Android требуется не менее 14 ГБ свободного места. Выберите другой диск.';
end;

procedure Integrate(Command: String);
var
  Code: Integer;
begin
  if not Exec(ExpandConstant('{app}\OrbitDroid.exe'), Command, ExpandConstant('{app}'), SW_HIDE, ewWaitUntilTerminated, Code)
    or (Code <> 0) then begin
    Log('OrbitDroid integration failed ' + IntToStr(Code));
    SuppressibleMsgBox('Не удалось обработать все ярлыки или файлы Android. Подробности в журнале orbit.log в папке данных.', mbError, MB_OK, IDOK);
  end;
end;

procedure CurStepChanged(CurStep: TSetupStep);
begin
  if CurStep = ssPostInstall then begin
    if WizardIsTaskSelected('desktop') then Integrate('--od-desktop')
    else Integrate('--od-install');
  end;
end;

function InitializeUninstall: Boolean;
begin
  Result := not InUse;
  if not Result then SuppressibleMsgBox(CloseMessage, mbInformation, MB_OK, IDOK);
end;

procedure CurUninstallStepChanged(Step: TUninstallStep);
begin
  if Step = usUninstall then begin
    if UninstallSilent then Integrate('--od-keep') else Integrate('--od-remove');
  end;
end;
