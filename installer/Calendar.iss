; Calendar インストーラー定義 (Inno Setup 6 / 7)
;
; 通常のリリースは GitHub Actions（.github/workflows/ci.yml）がタグの push で作る。
; 手元で作るときは、先にリリース発行を行うこと。SourceDir の既定値はこの発行先。
;   dotnet publish src\Calendar.App\Calendar.App.csproj -c Release -r win-x64 ^
;     --self-contained true -p:WindowsAppSDKSelfContained=true -o artifacts\win-x64\Calendar
;
; ビルド（版とアーキテクチャは呼び出し側が渡す。Spellbook の installer/Spellbook.iss と同じ形）:
;   "%LOCALAPPDATA%\Programs\Inno Setup 7\ISCC.exe" /DAppVersion=0.9.0 /DArch=x64 installer\Calendar.iss
;
; AppVersion は発行した Calendar.exe の製品バージョン（git のタグから MinVer が決めた版）を渡す。
; 発行物の版と食い違えば止まる。出力は artifacts\Calendar-Setup-v{版}-win-x64.exe。
;
; .NET ランタイムと Windows App Runtime を同梱した自己完結構成のため、
; 利用者側に前提ランタイムのインストールは不要（完全オフライン運用）。

#ifndef AppVersion
  #error AppVersion を /DAppVersion=x.y.z で渡すこと（発行した Calendar.exe の製品バージョンと合わせる）
#endif

; 発行は x64 だけ。ほかの値を渡されたら止める（動かないインストーラーを作らない）。
#ifndef Arch
  #define Arch "x64"
#endif
#if Arch != "x64"
  #error Arch は x64 だけ（Lo-Cal は x64 だけを配布する）
#endif

#ifndef SourceDir
  #define SourceDir "..\artifacts\win-" + Arch + "\Calendar"
#endif

#ifndef OutputDir
  #define OutputDir "..\artifacts"
#endif

#define AppName "Calendar"
#define AppPublisher "dlpd.me"
#define AppProductName "Lo-Cal (Calendar App) (x64)"
#define AppCopyright "Copyright (c) 2026 dlpd.me"
#define AppExeName "Calendar.exe"
#define AppUrl "https://github.com/dlpd-me/lo-cal"

#if !FileExists(SourcePath + SourceDir + "\" + AppExeName)
  #error 発行フォルダに Calendar.exe が無い。先に dotnet publish を実行すること
#endif

#define PublishedVersion GetStringFileInfo(SourcePath + SourceDir + "\" + AppExeName, "ProductVersion")
#if PublishedVersion == ""
  #error 発行した Calendar.exe から版を読めない
#endif
#if AppVersion != PublishedVersion
  #error AppVersion と発行した Calendar.exe の版が一致しない（古い発行物を包もうとしていないか）
#endif

; VersionInfoVersion は数字 4 つまでしか受け付けない。タグの無いコミットの開発版
; （0.9.1-alpha.0.3 の形）は「-」より前の 0.9.1 だけを入れる。表示用の AppVersion は完全な版のまま。
#if Pos("-", AppVersion) > 0
  #define NumericVersion Copy(AppVersion, 1, Pos("-", AppVersion) - 1)
#else
  #define NumericVersion AppVersion
#endif

[Setup]
AppId={{B7C1F2A4-6D51-4F0B-9E2C-3A5D8E7F1C90}
AppName={#AppName}
AppVersion={#AppVersion}
AppVerName={#AppName} {#AppVersion}
AppPublisher={#AppPublisher}
AppPublisherURL={#AppUrl}
AppSupportURL={#AppUrl}
AppUpdatesURL={#AppUrl}
VersionInfoVersion={#NumericVersion}
; setup.exe のプロパティ「詳細」タブ。製品名・著作権はアプリ本体の exe と揃える。
VersionInfoProductName={#AppProductName}
VersionInfoProductTextVersion={#AppVersion}
AppCopyright={#AppCopyright}
DefaultDirName={autopf}\{#AppName}
DefaultGroupName={#AppName}
DisableProgramGroupPage=yes
; 既定は管理者権限なしのユーザー単位インストール。必要なら開始時に選択できる。
PrivilegesRequired=lowest
PrivilegesRequiredOverridesAllowed=dialog
ArchitecturesAllowed=x64compatible
ArchitecturesInstallIn64BitMode=x64compatible
; Windows 11 以降（ビルド 22000）。Spellbook と同じ下限。
MinVersion=10.0.22000
OutputDir={#OutputDir}
OutputBaseFilename={#AppName}-Setup-v{#AppVersion}-win-{#Arch}
SetupIconFile=..\asset\calendar-icon-v4.ico
UninstallDisplayIcon={app}\{#AppExeName}
UninstallDisplayName={#AppName} {#AppVersion}
Compression=lzma2/max
SolidCompression=yes
WizardStyle=modern
; 同梱する Windows App SDK の使用許諾条件（NuGet パッケージの license.txt の全文）を
; 使用許諾の画面に出し、同意しなければ先へ進めない（条件 3(b)(ii)）。
; 冒頭で、Lo-Cal 本体の MIT ライセンスとは別のものであることを書いている。
; Windows App SDK の版を上げたら、このファイルもその版の license.txt に差し替える。
LicenseFile=..\dist\WindowsAppSDK-LICENSE.txt

[Languages]
Name: "japanese"; MessagesFile: "compiler:Languages\Japanese.isl"
Name: "english"; MessagesFile: "compiler:Default.isl"

[Tasks]
Name: "desktopicon"; Description: "{cm:CreateDesktopIcon}"; GroupDescription: "{cm:AdditionalIcons}"; Flags: unchecked

[Files]
; 旧版から消すファイルの一覧。インストール先には置かず、DeleteObsoleteFiles が読む。
Source: "obsolete-files.txt"; Flags: dontcopy
; 同梱文書は dist/ を正とする（LICENSE だけはリポジトリ直下）。Spellbook と同じ。
; 発行フォルダ側に既にコピーされていてもそちらは除外し、二重登録にならないようにする。
Source: "{#SourceDir}\*"; DestDir: "{app}"; Excludes: "README.txt,THIRD-PARTY-NOTICES.txt,LICENSE.txt,WindowsAppSDK-LICENSE.txt,WindowsAppSDK-NOTICE.txt"; Flags: ignoreversion recursesubdirs createallsubdirs
Source: "..\dist\README.txt"; DestDir: "{app}"; Flags: ignoreversion
Source: "..\dist\THIRD-PARTY-NOTICES.txt"; DestDir: "{app}"; Flags: ignoreversion
; 使用許諾の画面で見せた条件を、インストール後も読めるように残す。
Source: "..\dist\WindowsAppSDK-LICENSE.txt"; DestDir: "{app}"; Flags: ignoreversion
; Windows App SDK のパッケージが添える第三者の通知（NOTICE.txt の原文）。Spellbook と同じ。
Source: "..\dist\WindowsAppSDK-NOTICE.txt"; DestDir: "{app}"; Flags: ignoreversion
Source: "..\LICENSE"; DestDir: "{app}"; DestName: "LICENSE.txt"; Flags: ignoreversion

[Icons]
; AppUserModelID は、既定のアイコン（Lo-Cal ライト）の ID（AppIcons.AppUserModelId）と揃える。
; 揃えないと、ショートカットから起動したウィンドウとピン留めが別のアプリ扱いになる。
; タスクバーは同じ ID のショートカットのアイコンでボタンを描くので、アイコンも Lo-Cal ライトにする
; （exe に埋め込んだアイコンは Lo-Cal ダークの図案のため、指定しないと既定のボタンがダークで描かれる）。
Name: "{group}\{#AppName}"; Filename: "{app}\{#AppExeName}"; IconFilename: "{app}\Assets\calendar-mist.ico"; AppUserModelID: "dlpd.me.LoCal.Calendar"
Name: "{autodesktop}\{#AppName}"; Filename: "{app}\{#AppExeName}"; IconFilename: "{app}\Assets\calendar-mist.ico"; AppUserModelID: "dlpd.me.LoCal.Calendar"; Tasks: desktopicon

[Run]
Filename: "{app}\{#AppExeName}"; Description: "{cm:LaunchProgram,{#AppName}}"; Flags: nowait postinstall skipifsilent

; 設定と購読中カレンダーは %LOCALAPPDATA%\Calendar に保存される。
; 再インストール時に引き継げるよう、アンインストールでは削除しない。

[Code]
const
  StartupRunKey = 'Software\Microsoft\Windows\CurrentVersion\Run';
  StartupApprovedKey = 'Software\Microsoft\Windows\CurrentVersion\Explorer\StartupApproved\Run';
  StartupValueName = 'Lo-Cal';
  ReparsePointAttribute = $400;
  { [Setup] の AppId に _is1 を付けたもの。Inno Setup がインストール先を記録するキー。 }
  UninstallKey = 'Software\Microsoft\Windows\CurrentVersion\Uninstall\{B7C1F2A4-6D51-4F0B-9E2C-3A5D8E7F1C90}_is1';

var
  UpgradingOwnInstall: Boolean;

{ リンク（ジャンクションなど）ではない、ふつうのフォルダーか。 }
function IsPlainDirectory(Dir: String): Boolean;
var
  FindRec: TFindRec;
begin
  Result := False;
  if FindFirst(Dir, FindRec) then
  begin
    Result := (FindRec.Attributes and FILE_ATTRIBUTE_DIRECTORY <> 0) and
      (FindRec.Attributes and ReparsePointAttribute = 0);
    FindClose(FindRec);
  end;
end;

{ 旧版（0.9.2 まで）が入れていて、今は入れない WinUI の言語のフォルダー名。カンマで終わる。
  今も入れる言語（Calendar.App.csproj の WinUiLanguages）は書かない。 }
function OldWinUiLanguages: String;
begin
  Result :=
    'af-ZA,am-ET,ar-SA,as-IN,az-Latn-AZ,bg-BG,bn-IN,bs-Latn-BA,ca-ES,ca-Es-VALENCIA,cs-CZ,' +
    'cy-GB,da-DK,de-DE,el-GR,es-ES,es-MX,et-EE,eu-ES,fa-IR,fi-FI,fil-PH,fr-CA,fr-FR,ga-IE,' +
    'gd-gb,gl-ES,gu-IN,he-IL,hi-IN,hr-HR,hu-HU,hy-AM,id-ID,is-IS,it-IT,ka-GE,kk-KZ,km-KH,' +
    'kn-IN,ko-KR,kok-IN,lb-LU,lo-LA,lt-LT,lv-LV,mi-NZ,mk-MK,ml-IN,mr-IN,ms-MY,mt-MT,nb-NO,' +
    'ne-NP,nl-NL,nn-NO,or-IN,pa-IN,pl-PL,pt-BR,pt-PT,quz-PE,ro-RO,ru-RU,sk-SK,sl-SI,sq-AL,' +
    'sr-Cyrl-BA,sr-Cyrl-RS,sr-Latn-RS,sv-SE,ta-IN,te-IN,th-TH,tr-TR,tt-RU,ug-CN,uk-UA,ur-PK,' +
    'uz-Latn-UZ,vi-VN,zh-CN,zh-TW,';
end;

procedure DeleteOldWinUiFile(FileName: String);
begin
  if FileExists(FileName) and not DeleteFile(FileName) then
    Log('旧版の言語別ファイルを消せなかった（動作には影響しない）: ' + FileName);
end;

{ 旧版が入れた言語別の文言を消す。Inno Setup は新しい版に無いファイルを残すため。
  消すのは、上の一覧のフォルダーにある 2 種類のファイルだけ。リンク（ジャンクションなど）の先は
  旧版が入れたものではないので触らない。フォルダーは空のときだけ消える（RemoveDir は空でなければ消さない）。 }
procedure DeleteOldWinUiLanguages;
var
  Rest, Dir: String;
  P: Integer;
begin
  Rest := OldWinUiLanguages;
  P := Pos(',', Rest);
  while P > 0 do
  begin
    Dir := ExpandConstant('{app}\') + Copy(Rest, 1, P - 1);
    Delete(Rest, 1, P);
    P := Pos(',', Rest);

    if IsPlainDirectory(Dir) then
    begin
      DeleteOldWinUiFile(Dir + '\Microsoft.ui.xaml.dll.mui');
      DeleteOldWinUiFile(Dir + '\Microsoft.UI.Xaml.Phone.dll.mui');
      RemoveDir(Dir);
    end;
  end;
end;

{ 旧版が入れていて今は入れないファイル（Native AOT で exe にまとまった DLL など）を消す。
  消すのは obsolete-files.txt に書いたファイルだけ。リンクのフォルダーの先は触らず、フォルダーは空のときだけ消える。 }
procedure DeleteObsoleteFiles;
var
  Lines: TArrayOfString;
  I: Integer;
  Name, FileName, SubDir: String;
begin
  try
    ExtractTemporaryFile('obsolete-files.txt');
  except
    Log('旧版のファイルの一覧を取り出せなかった（動作には影響しない）: ' + GetExceptionMessage);
    exit;
  end;
  if not LoadStringsFromFile(ExpandConstant('{tmp}\obsolete-files.txt'), Lines) then
  begin
    Log('旧版のファイルの一覧を読めなかった（動作には影響しない）');
    exit;
  end;

  for I := 0 to GetArrayLength(Lines) - 1 do
  begin
    Name := Trim(Lines[I]);
    if (Name = '') or (Pos(';', Name) > 0) or (Pos('..', Name) > 0) or (Pos(':', Name) > 0) then
      continue;

    FileName := ExpandConstant('{app}\') + Name;
    SubDir := '';
    if Pos('\', Name) > 0 then
      SubDir := ExtractFileDir(FileName);

    if (SubDir = '') or IsPlainDirectory(SubDir) then
    begin
      if FileExists(FileName) and not DeleteFile(FileName) then
        Log('旧版のファイルを消せなかった（動作には影響しない）: ' + FileName);
      if SubDir <> '' then
        RemoveDir(SubDir);
    end;
  end;
end;

{ インストール先が、このインストーラーで入れた旧版の Lo-Cal か。
  片付けるファイルには System.*.dll のようにほかの .NET アプリも使う名前があるので、名前だけでは消さない。
  Lo-Cal の登録（AppId）が同じフォルダーを指し、旧版の本体とアンインストーラーが実際にあるときだけ真。
  本体は、どの版にもあるファイルで見分ける。Calendar.dll と Calendar.Core.dll は、Native AOT の版には無い。
  版は比べない。途中で失敗した更新の再試行では、登録と exe の版が食い違うことがあるため。 }
function IsOwnInstall: Boolean;
var
  Dir, Registered, Uninstaller: String;
begin
  Dir := RemoveBackslashUnlessRoot(ExpandConstant('{app}'));
  Result :=
    RegQueryStringValue(HKA, UninstallKey, 'Inno Setup: App Path', Registered) and
    (CompareText(RemoveBackslashUnlessRoot(Registered), Dir) = 0) and
    RegQueryStringValue(HKA, UninstallKey, 'UninstallString', Uninstaller) and
    (CompareText(ExtractFileDir(RemoveQuotes(Uninstaller)), Dir) = 0) and
    FileExists(RemoveQuotes(Uninstaller)) and
    FileExists(Dir + '\{#AppExeName}') and
    FileExists(Dir + '\Calendar.pri') and
    FileExists(Dir + '\MainWindow.xbf');
end;

{ 旧版かどうかは、ファイルと登録を書き換える前（ssInstall）に確かめる。
  片付けは、新しいファイルを入れ終えてから行う。途中で失敗・中止したときは ssPostInstall に来ないので、
  旧版のファイルは残る（ここで消したものは、Inno Setup のロールバックでは戻らない）。 }
procedure CurStepChanged(CurStep: TSetupStep);
begin
  if CurStep = ssInstall then
  begin
    UpgradingOwnInstall := IsOwnInstall;
    if not UpgradingOwnInstall then
      Log('旧版の Lo-Cal のインストール先と確認できないので、旧版のファイルは片付けない');
  end
  else if (CurStep = ssPostInstall) and UpgradingOwnInstall then
  begin
    DeleteOldWinUiLanguages;
    DeleteObsoleteFiles;
  end;
end;

{ 登録されたコマンドラインから exe のパスを取り出す（引用符で囲まれていれば外す）。 }
function StartupExePath(Command: String): String;
var
  P: Integer;
begin
  Result := Trim(Command);
  if (Length(Result) > 0) and (Result[1] = '"') then
  begin
    Delete(Result, 1, 1);
    P := Pos('"', Result);
    if P > 0 then
      Result := Copy(Result, 1, P - 1);
  end;
end;

{ スタートアップ起動（設定画面でオンにするとアプリが HKCU の Run に登録する）を、アンインストール時に消す。
  ZIP 版など別の場所の exe を指す登録は残すため、登録先がこのインストール先の exe と一致するときだけ、
  Run の値とタスク マネージャーの有効・無効の記録（StartupApproved\Run）を消す。 }
procedure CurUninstallStepChanged(CurUninstallStep: TUninstallStep);
var
  Command: String;
begin
  if CurUninstallStep <> usUninstall then
    exit;

  if RegQueryStringValue(HKCU, StartupRunKey, StartupValueName, Command) and
     (CompareText(StartupExePath(Command), ExpandConstant('{app}\{#AppExeName}')) = 0) then
  begin
    RegDeleteValue(HKCU, StartupRunKey, StartupValueName);
    RegDeleteValue(HKCU, StartupApprovedKey, StartupValueName);
  end;
end;
