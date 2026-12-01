#define MyAppName "MyResearchAssistant"
#ifndef MyAppVersion
  #define MyAppVersion "2.6.0"
#endif
#define MyAppPublisher "MyResearchAssistant"
#define MyAppExeName "MRA.App.exe"
#define MyAppURL "https://github.com/attacker2007/MyResearchAssistant"

[Setup]
AppId={{8E9F4D32-9C7A-4F8B-B6A1-4E2A9D8F2026}
AppName={#MyAppName}
AppVersion={#MyAppVersion}
AppPublisher={#MyAppPublisher}
AppPublisherURL={#MyAppURL}
AppSupportURL={#MyAppURL}/issues
AppUpdatesURL={#MyAppURL}/releases
DefaultDirName={autopf}\{#MyAppName}
DefaultGroupName={#MyAppName}
PrivilegesRequired=lowest
PrivilegesRequiredOverridesAllowed=dialog
DisableWelcomePage=no
DisableDirPage=no
DisableProgramGroupPage=no
DisableReadyPage=no
CloseApplications=yes
RestartApplications=yes
OutputDir=..\..\release-assets
OutputBaseFilename=MRA-{#MyAppVersion}-win-setup
Compression=lzma2/ultra64
SolidCompression=yes
LZMAUseSeparateProcess=yes
WizardStyle=modern

[Types]
Name: "minimal"; Description: "Core App Only (Recommended — lightweight)"
Name: "custom"; Description: "Custom (Choose Optional Plugins)"; Flags: iscustom

[Components]
Name: "core"; Description: "MyResearchAssistant Core App"; Types: minimal custom; Flags: fixed
Name: "plugins"; Description: "Optional Plugins (Tiny DLLs — can also be installed later in-app)"; Types: custom
Name: "plugins\pdfreader"; Description: "PDF Reader, Annotator & Online Saver"; Types: custom
Name: "plugins\mindmaps"; Description: "Mind Maps & Diagrams (Mermaid)"; Types: custom
Name: "plugins\deepanalysis"; Description: "Deeper Research Analysis (Matrix, Gaps, Peer Review)"; Types: custom
Name: "plugins\multiai"; Description: "Multi-AI Arena & Ensemble"; Types: custom
Name: "plugins\refmanagers"; Description: "Reference Managers (Zotero, Mendeley, BibTeX/RIS)"; Types: custom
Name: "plugins\webviewer"; Description: "Webpage Renderer & Preview"; Types: custom
Name: "plugins\themes"; Description: "Extra Themes Pack"; Types: custom
Name: "plugins\researchtools"; Description: "Research Companion Pack (Podcast, Flashcards, Snowballing)"; Types: custom

[Languages]
Name: "english"; MessagesFile: "compiler:Default.isl"

[Tasks]
Name: "desktopicon"; Description: "Create a &Desktop shortcut"; GroupDescription: "Shortcuts:"
Name: "startmenuicon"; Description: "Create a &Start Menu shortcut"; GroupDescription: "Shortcuts:"
Name: "autostart"; Description: "Launch {#MyAppName} automatically when Windows starts"; GroupDescription: "Startup:"; Flags: unchecked

[Files]
Source: "..\..\publish\windows-x64\*"; DestDir: "{app}"; Flags: ignoreversion recursesubdirs createallsubdirs
Source: "..\..\release-assets\MRA.Plugin.PdfReader.dll"; DestDir: "{localappdata}\com.myresearchassistant.mra\Data\plugins"; Components: plugins\pdfreader; Flags: ignoreversion
Source: "..\..\release-assets\MRA.Plugin.MindMaps.dll"; DestDir: "{localappdata}\com.myresearchassistant.mra\Data\plugins"; Components: plugins\mindmaps; Flags: ignoreversion
Source: "..\..\release-assets\MRA.Plugin.DeepAnalysis.dll"; DestDir: "{localappdata}\com.myresearchassistant.mra\Data\plugins"; Components: plugins\deepanalysis; Flags: ignoreversion
Source: "..\..\release-assets\MRA.Plugin.MultiAi.dll"; DestDir: "{localappdata}\com.myresearchassistant.mra\Data\plugins"; Components: plugins\multiai; Flags: ignoreversion
Source: "..\..\release-assets\MRA.Plugin.ReferenceManagers.dll"; DestDir: "{localappdata}\com.myresearchassistant.mra\Data\plugins"; Components: plugins\refmanagers; Flags: ignoreversion
Source: "..\..\release-assets\MRA.Plugin.WebViewer.dll"; DestDir: "{localappdata}\com.myresearchassistant.mra\Data\plugins"; Components: plugins\webviewer; Flags: ignoreversion
Source: "..\..\release-assets\MRA.Plugin.Themes.dll"; DestDir: "{localappdata}\com.myresearchassistant.mra\Data\plugins"; Components: plugins\themes; Flags: ignoreversion
Source: "..\..\release-assets\MRA.Plugin.ResearchTools.dll"; DestDir: "{localappdata}\com.myresearchassistant.mra\Data\plugins"; Components: plugins\researchtools; Flags: ignoreversion

[Icons]
Name: "{autoprograms}\{#MyAppName}"; Filename: "{app}\{#MyAppExeName}"; Tasks: startmenuicon
Name: "{autodesktop}\{#MyAppName}"; Filename: "{app}\{#MyAppExeName}"; Tasks: desktopicon

[Registry]
Root: HKCU; Subkey: "Software\Microsoft\Windows\CurrentVersion\Run"; ValueType: string; ValueName: "{#MyAppName}"; ValueData: """{app}\{#MyAppExeName}"""; Flags: uninsdeletevalue; Tasks: autostart

[Run]
Filename: "{app}\{#MyAppExeName}"; Description: "Launch {#MyAppName}"; Flags: nowait postinstall
