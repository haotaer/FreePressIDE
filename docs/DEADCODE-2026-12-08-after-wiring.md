# 孤立代码扫描报告

仓库：D:\FreePressProjects\C#.netFreePressIDE  
扫描时间：2026-12-08 12:43  
范围：src / FreeDebugger / FreeFdclRuntime，共 298 个 .cs，声明 15496 个

判定口径：Roslyn 语法树 + 两遍扫描。第一遍登记所有声明的名字位置，第二遍把「不是声明名」的标识符算作引用，所以同名声明跨文件重复不会算错。
按可见性分作用域：private 只查本文件，internal 查本工程，public/protected 查全仓库。
已排除：接口成员、override/abstract/partial/extern、虚成员、显式接口实现、带反射/序列化特性的成员、枚举/委托/接口类型、常见同名词（Text/Name/Value 等 60 余个）、构造函数与索引器。
残留风险：反射、DI 容器、脚本（AutoLISP/UG DLX）按字符串调用不会体现在 C# 引用数里，这类命中会落到「六、只有字符串/XAML/资源引用」，请对照确认。

## 总览

| 分类 | 数量 |
| --- | --- |
| 未被任何工程编译的文件 | 0 |
| 零引用类型 | 234 |
| 零引用私有/内部成员 | 42 |
| 零引用公开成员 | 1303 |
| 仅被字符串/XAML/资源引用 | 111 |

## 一、没被任何 csproj 编译的源文件

无：三个工程的 Compile 包含项覆盖了全部 298 个文件。

## 二、完全孤立文件（0，文件里所有类型都没人引用）

无。

## 三、零引用类型（234，含外壳/占位实现）

| 类型 | 种类 | 声明位置 | 备注 |
| --- | --- | --- | --- |
| `LispCompletionContext` | class | `FreeDebugger\src\Core\LispIdeTypes.cs:55` |  |
| `LispSymbolEventArgs` | class | `FreeDebugger\src\Core\LispIdeTypes.cs:72` |  |
| `LispCompletionContext` | class | `src\Core\LispIdeTypes.cs:55` |  |
| `LispSymbolEventArgs` | class | `src\Core\LispIdeTypes.cs:72` |  |
| `LispIdePluginAttribute` | class | `src\Core\PluginApi\PluginContracts.cs:12` |  |
| `BreakpointSpec` | class | `src\Debug\CSharpDebugger.cs:13` |  |
| `AiRefactoringAdvisor` | class | `src\Editing\AiServices.cs:98` |  |
| `AiErrorExplainer` | class | `src\Editing\AiServices.cs:132` |  |
| `AiTestGenerator` | class | `src\Editing\AiServices.cs:150` |  |
| `AiCodeExplainer` | class | `src\Editing\AiServices.cs:321` |  |
| `AiCommitGenerator` | class | `src\Editing\AiServices.cs:343` |  |
| `AiCodeTranslator` | class | `src\Editing\AiServices.cs:359` |  |
| `AiRegexGenerator` | class | `src\Editing\AiServices.cs:375` |  |
| `AiPerformanceAnalyzer` | class | `src\Editing\AiServices.cs:393` |  |
| `AiSecurityScanner` | class | `src\Editing\AiServices.cs:413` |  |
| `AiVariableNamer` | class | `src\Editing\AiServices.cs:431` |  |
| `AiComplexityAnalyzer` | class | `src\Editing\AiServices.cs:449` |  |
| `AiDependencyAnalyzer` | class | `src\Editing\AiServices.cs:467` |  |
| `AiCodeSummarizer` | class | `src\Editing\AiServices.cs:485` |  |
| `AiNaturalLanguageCoder` | class | `src\Editing\AiServices.cs:501` |  |
| `AiChatPanel` | class | `src\Editing\AiServices.cs:517` |  |
| `CppSnippetProvider` | class | `src\Editing\AutoCADContrib.cs:633` |  |
| `BookmarkMarginRenderer` | class | `src\Editing\BookmarkSystem.cs:256` |  |
| `BookmarksPanel` | class | `src\Editing\BookmarkSystem.cs:290` |  |
| `CodeActionLightbulbController` | class | `src\Editing\CodeActionLightbulb.cs:184` |  |
| `ColorDecorationRenderer` | class | `src\Editing\ColorDecorator.cs:201` |  |
| `CSharpGoToDefinition` | class | `src\Editing\CSharpLanguageService.cs:120` |  |
| `CSharpFindReferences` | class | `src\Editing\CSharpLanguageService.cs:177` |  |
| `CSharpRename` | class | `src\Editing\CSharpLanguageService.cs:228` |  |
| `CSharpHoverProvider` | class | `src\Editing\CSharpLanguageService.cs:832` |  |
| `CSharpCompletionProvider` | class | `src\Editing\CSharpLanguageService.cs:904` |  |
| `CSharpCodeLensProvider` | class | `src\Editing\CSharpLanguageService.cs:951` |  |
| `CSharpSnippetProvider` | class | `src\Editing\CSharpLanguageService.cs:1147` |  |
| `DebugToolbar` | class | `src\Editing\DebugContrib.cs:116` |  |
| `GotoLineWindow` | class | `src\Editing\DebugContrib.cs:178` |  |
| `CodeLensController` | class | `src\Editing\DebugContrib.cs:287` |  |
| `FloatingMenuController` | class | `src\Editing\DebugContrib.cs:316` |  |
| `SectionHeaderDetector` | class | `src\Editing\DebugContrib.cs:346` |  |
| `ReadOnlyMessageController` | class | `src\Editing\DebugContrib.cs:370` |  |
| `BracketMatchingController` | class | `src\Editing\DebugContrib.cs:513` |  |
| `CaretOperationsController` | class | `src\Editing\DebugContrib.cs:562` |  |
| `OutlinePanel` | class | `src\Editing\DebugContrib.cs:811` |  |
| `DropPasteController` | class | `src\Editing\DebugContrib.cs:1065` |  |
| `DapClient` | class | `src\Editing\DebugEnhanced.cs:464` |  |
| `DebuggerDescriptor` | class | `src\Editing\DebugModelService.cs:110` |  |
| `ExceptionWidget` | class | `src\Editing\DebugModelService.cs:157` |  |
| `DebugHoverController` | class | `src\Editing\DebugModelService.cs:325` |  |
| `DebugAnsiHandler` | class | `src\Editing\DebugModelService.cs:375` |  |
| `LoadedScriptsView` | class | `src\Editing\DebugModelService.cs:481` |  |
| `DisassemblyView` | class | `src\Editing\DebugModelService.cs:527` |  |
| `DebugViewlet` | class | `src\Editing\DebugModelService.cs:591` |  |
| `DebugSessionPicker` | class | `src\Editing\DebugModelService.cs:847` |  |
| `ReplFilter` | class | `src\Editing\DebugModelService.cs:876` |  |
| `NullDebugService` | class | `src\Editing\DebugModelService.cs:895` |  |
| `DAPClient` | class | `src\Editing\DebugService.cs:33` |  |
| `DebugConsole` | class | `src\Editing\DebugService.cs:111` |  |
| `IndentationController` | class | `src\Editing\DebugService.cs:232` |  |
| `MultiDiffEditorPanel` | class | `src\Editing\DebugService.cs:262` |  |
| `ProcessExplorerPanel` | class | `src\Editing\DebugService.cs:297` |  |
| `WelcomeWalkthroughWindow` | class | `src\Editing\DebugService.cs:361` |  |
| `SplashWindow` | class | `src\Editing\DebugService.cs:558` |  |
| `DesignerCanvas` | class | `src\Editing\DesignerContrib.cs:627` |  |
| `DesignerWorkspace` | class | `src\Editing\DesignerTools.cs:1456` |  |
| `SymbolKindNames` | class | `src\Editing\DocumentSymbols.cs:31` |  |
| `DocumentSymbolBreadcrumbProvider` | class | `src\Editing\DocumentSymbols.cs:380` |  |
| `ColumnSelectionController` | class | `src\Editing\EditorCommands.cs:215` |  |
| `IndentGuidesRenderer` | class | `src\Editing\EditorCommands.cs:224` |  |
| `InlayHintsRenderer` | class | `src\Editing\EditorCommands.cs:377` |  |
| `ClipboardController` | class | `src\Editing\EditorCommands.cs:424` |  |
| `UnicodeHighlighter` | class | `src\Editing\EditorCommands.cs:586` |  |
| `InsertFinalNewlineController` | class | `src\Editing\EditorCommands.cs:676` |  |
| `TrimWhitespaceController` | class | `src\Editing\EditorCommands.cs:690` |  |
| `BracketMatchHighlighter` | class | `src\Editing\EditorContribActions.cs:29` |  |
| `SelectToBracketController` | class | `src\Editing\EditorContribActions.cs:145` |  |
| `SectionHeaderRenderer` | class | `src\Editing\EditorContribActions.cs:237` |  |
| `PlaceholderTextRenderer` | class | `src\Editing\EditorContribActions.cs:357` |  |
| `UnusualLineTerminatorDetector` | class | `src\Editing\EditorContribActions.cs:390` |  |
| `MiddleScrollController` | class | `src\Editing\EditorContribActions.cs:437` |  |
| `SmartPasteController` | class | `src\Editing\EditorContribActions.cs:466` |  |
| `EditorStateManager` | class | `src\Editing\EditorContribActions.cs:523` |  |
| `GpuAccelerationInfo` | class | `src\Editing\EditorContribActions.cs:568` |  |
| `DiffEntry` | class | `src\Editing\EditorContribCore.cs:782` |  |
| `SettingSchema` | class | `src\Editing\EditorContribCore.cs:919` |  |
| `KeybindingEntry` | class | `src\Editing\EditorContribCore.cs:1147` |  |
| `TabStop` | class | `src\Editing\EditorContribExtras.cs:44` |  |
| `MultiCursorController` | class | `src\Editing\EditorContribExtras.cs:304` |  |
| `WordHighlighter` | class | `src\Editing\EditorContribExtras.cs:612` |  |
| `BracketGuidesRenderer` | class | `src\Editing\EditorContribExtras.cs:710` |  |
| `DragDropTextController` | class | `src\Editing\EditorContribExtras.cs:787` |  |
| `FindMatchHighlighter` | class | `src\Editing\EditorContribExtras.cs:871` |  |
| `GitChangeItem` | class | `src\Editing\EditorContribExtras.cs:1009` |  |
| `MultiCursorEnhancedService` | class | `src\Editing\EditorEnhanced.cs:261` |  |
| `MergeEditorWindow` | class | `src\Editing\EditorFeaturesExtended.cs:48` |  |
| `InlineCompletionsController` | class | `src\Editing\EditorFeaturesExtended.cs:196` |  |
| `SmartPasteIntoController` | class | `src\Editing\EditorFeaturesExtended.cs:323` |  |
| `DragAndDropController` | class | `src\Editing\EditorFeaturesExtended.cs:362` |  |
| `LinkedEditingController` | class | `src\Editing\EditorFeaturesExtended.cs:388` |  |
| `CallHierarchyProvider` | class | `src\Editing\EditorFeaturesExtended.cs:495` |  |
| `ColorPickerController` | class | `src\Editing\EditorFeaturesExtended.cs:577` |  |
| `StickyScrollRenderer` | class | `src\Editing\EditorFeaturesExtended.cs:633` |  |
| `MultiDiffEditorWindow` | class | `src\Editing\EditorFeaturesExtended.cs:675` |  |
| `WelcomePage` | class | `src\Editing\EditorFeaturesExtended.cs:810` |  |
| `CommandPaletteEnhanced` | class | `src\Editing\EditorFeaturesExtended.cs:884` |  |
| `InteractiveWindow` | class | `src\Editing\EditorFeaturesExtended.cs:955` |  |
| `ImagePreviewWindow` | class | `src\Editing\EditorFeaturesExtended.cs:1016` |  |
| `MarkdownPreviewWindow` | class | `src\Editing\EditorFeaturesExtended.cs:1039` |  |
| `EditSession` | class | `src\Editing\EditorFeaturesExtended.cs:1178` |  |
| `IssueReporterWindow` | class | `src\Editing\EditorFeaturesExtended.cs:1262` |  |
| `FormattingEdit` | class | `src\Editing\EditorFeaturesLanguage.cs:139` |  |
| `MarkersPanel` | class | `src\Editing\EditorFeaturesLanguage.cs:233` |  |
| `Setting` | class | `src\Editing\EditorFeaturesLanguage.cs:532` |  |
| `CommentReply` | class | `src\Editing\EditorFeaturesLanguage.cs:623` |  |
| `InlayHintsController` | class | `src\Editing\EditorFeaturesLanguage.cs:674` |  |
| `RenameWindow` | class | `src\Editing\EditorFeaturesLanguage.cs:743` |  |
| `WordOperationsController` | class | `src\Editing\EditorFeaturesLanguage.cs:866` |  |
| `GotoErrorController` | class | `src\Editing\EditorFeaturesLanguage.cs:936` |  |
| `DocumentHighlightRenderer` | class | `src\Editing\EditorFeaturesLanguage.cs:975` |  |
| `InsertFinalNewlineService` | class | `src\Editing\EditorFeaturesLanguage.cs:1129` |  |
| `LongLinesHelper` | class | `src\Editing\EditorFeaturesLanguage.cs:1160` |  |
| `UnusualLineTerminatorsDetector` | class | `src\Editing\EditorFeaturesLanguage.cs:1171` |  |
| `AnchorSelectController` | class | `src\Editing\EditorFeaturesLanguage.cs:1195` |  |
| `GotoSymbolWindow` | class | `src\Editing\EditorFeaturesLanguage.cs:1220` |  |
| `UnicodeHighlightRenderer` | class | `src\Editing\EditorFeaturesLanguage.cs:1260` |  |
| `LinkDetector` | class | `src\Editing\EditorFeaturesMain.cs:34` |  |
| `PeekDefinitionWindow` | class | `src\Editing\EditorFeaturesMain.cs:94` |  |
| `ReferencesFinder` | class | `src\Editing\EditorFeaturesMain.cs:203` |  |
| `CodeActionEntry` | class | `src\Editing\EditorFeaturesMain.cs:292` |  |
| `CompletionProvider` | class | `src\Editing\EditorFeaturesMain.cs:419` |  |
| `ParameterInfo` | class | `src\Editing\EditorFeaturesMain.cs:559` |  |
| `SignatureHelpController` | class | `src\Editing\EditorFeaturesMain.cs:569` |  |
| `DocumentOutlineWindow` | class | `src\Editing\EditorFeaturesMain.cs:676` |  |
| `MarkerGutterRenderer` | class | `src\Editing\EditorFeaturesMain.cs:830` |  |
| `SnippetCompletionProvider` | class | `src\Editing\EditorFeaturesMain.cs:871` |  |
| `FoldingManagerEnhanced` | class | `src\Editing\EditorFeaturesMain.cs:986` |  |
| `OverviewRuler` | class | `src\Editing\EditorFeaturesMain.cs:1126` |  |
| `TypeHierarchyWindow` | class | `src\Editing\EditorFeaturesMain.cs:1179` |  |
| `InlineProgressIndicator` | class | `src\Editing\EditorFeaturesMain.cs:1216` |  |
| `AccessibleViewWindow` | class | `src\Editing\EditorFeaturesMain.cs:1241` |  |
| `LimitIndicator` | class | `src\Editing\EditorFeaturesMain.cs:1307` |  |
| `RemoteIndicator` | class | `src\Editing\EditorFeaturesMain.cs:1553` |  |
| `ProcessExplorerWindow` | class | `src\Editing\EditorFeaturesMain.cs:1579` |  |
| `TimelineItem` | class | `src\Editing\EditorFeaturesMain.cs:1707` |  |
| `EmmetExpander` | class | `src\Editing\EditorFeaturesMain.cs:1776` |  |
| `CommentEntry` | class | `src\Editing\EditorFeaturesMain.cs:1851` |  |
| `SearchEditorWindow` | class | `src\Editing\EditorFeaturesMain.cs:1893` |  |
| `InteractivePlayground` | class | `src\Editing\EditorFeaturesMisc.cs:95` |  |
| `ContextKeyContext` | class | `src\Editing\EditorLanguageFeatures.cs:927` |  |
| `SelectionClipboardController` | class | `src\Editing\EditorPlatform.cs:376` |  |
| `SemanticHighlighter` | class | `src\Editing\EditorPlatform.cs:414` |  |
| `LongLinesWarningRenderer` | class | `src\Editing\EditorPlatform.cs:696` |  |
| `EncodingDetector` | class | `src\Editing\EncodingService.cs:52` |  |
| `EncodingSelectionDialog` | class | `src\Editing\EncodingService.cs:292` |  |
| `ExtensionGalleryWindow` | class | `src\Editing\ExtensionsContrib.cs:193` |  |
| `MergeConflictResolver` | class | `src\Editing\ExtensionsContrib.cs:234` |  |
| `ReferencesViewPanel` | class | `src\Editing\ExtensionsContrib.cs:351` |  |
| `SimpleBrowserWindow` | class | `src\Editing\ExtensionsContrib.cs:436` |  |
| `FindReplaceController` | class | `src\Editing\FindWidget.cs:452` |  |
| `WorkspaceEdit` | class | `src\Editing\LanguageProviders.cs:809` |  |
| `DocumentFilter` | class | `src\Editing\LanguageProviders.cs:932` |  |
| `NxGeometryHelpers` | class | `src\Editing\NxOpenContrib.cs:204` |  |
| `NxFeaMesh` | class | `src\Editing\NxOpenContrib.cs:444` |  |
| `NxFeaLoad` | class | `src\Editing\NxOpenContrib.cs:445` |  |
| `NxFeaConstraint` | class | `src\Editing\NxOpenContrib.cs:446` |  |
| `ProblemMatcherRegistry` | class | `src\Editing\ProblemsContrib.cs:111` |  |
| `ProblemPanel` | class | `src\Editing\ProblemsContrib.cs:322` |  |
| `ErrorBoundary` | class | `src\Editing\ProblemsContrib.cs:552` |  |
| `QuickFixWindow` | class | `src\Editing\ProblemsContrib.cs:740` |  |
| `ErrorListWindow` | class | `src\Editing\ProblemsContrib.cs:969` |  |
| `RainbowBracketSettings` | class | `src\Editing\RainbowBrackets.cs:127` |  |
| `RegexReplacePreviewDialog` | class | `src\Editing\RegexReplacePreviewService.cs:130` |  |
| `GitBranchInfo` | class | `src\Editing\ScmContrib.cs:24` |  |
| `GitStashEntry` | class | `src\Editing\ScmContrib.cs:32` |  |
| `GitTagInfo` | class | `src\Editing\ScmContrib.cs:39` |  |
| `InlineDiffDecorator` | class | `src\Editing\ScmContrib.cs:425` |  |
| `GitBlameDecorator` | class | `src\Editing\ScmContrib.cs:531` |  |
| `WebviewPanel` | class | `src\Editing\ScmService.cs:788` |  |
| `ReplacePreviewBuilder` | class | `src\Editing\SearchEnhanced.cs:426` |  |
| `SnippetTransform` | class | `src\Editing\SnippetParser.cs:155` |  |
| `SnippetSession` | class | `src\Editing\SnippetParser.cs:433` |  |
| `SuggestController` | class | `src\Editing\SuggestWidget.cs:319` |  |
| `SurroundWithDialog` | class | `src\Editing\SurroundWithService.cs:164` |  |
| `TerminalCapabilityStore` | class | `src\Editing\TerminalEnhanced.cs:43` |  |
| `ExtensionDependency` | class | `src\Editing\TerminalTestContrib.cs:306` |  |
| `SourceControlInputBox` | class | `src\Editing\TerminalTestContrib.cs:321` |  |
| `SourceControlResourceGroup` | class | `src\Editing\TerminalTestContrib.cs:322` |  |
| `TypeHierarchyEnhancedWindow` | class | `src\Editing\TypeHierarchyEnhanced.cs:138` |  |
| `WordDistance` | class | `src\Editing\WordPartOperations.cs:135` |  |
| `WordContextTracker` | class | `src\Editing\WordPartOperations.cs:156` |  |
| `ExtensionsGalleryWindow` | class | `src\Editing\WorkbenchContribAdmin.cs:138` |  |
| `NotebookEditorWindow` | class | `src\Editing\WorkbenchContribAdmin.cs:315` |  |
| `LanguageDetector` | class | `src\Editing\WorkbenchContribAdmin.cs:378` |  |
| `SplashScreenWindow` | class | `src\Editing\WorkbenchContribAdmin.cs:442` |  |
| `ImageCarouselWindow` | class | `src\Editing\WorkbenchContribAdmin.cs:719` |  |
| `OnboardingWindow` | class | `src\Editing\WorkbenchContribAdmin.cs:756` |  |
| `WalkthroughWindow` | class | `src\Editing\WorkbenchContribAdmin.cs:813` |  |
| `CanvasWindow` | class | `src\Editing\WorkbenchContribAdmin.cs:870` |  |
| `McpManagerWindow` | class | `src\Editing\WorkbenchContribAdvanced.cs:236` |  |
| `ChatWindow` | class | `src\Editing\WorkbenchContribAdvanced.cs:312` |  |
| `RemoteCodingAgentWindow` | class | `src\Editing\WorkbenchContribAdvanced.cs:467` |  |
| `ReplNotebookWindow` | class | `src\Editing\WorkbenchContribAdvanced.cs:659` |  |
| `GettingStartedWindow` | class | `src\Editing\WorkbenchContribAdvanced.cs:722` |  |
| `WelcomeOnboardingWindow` | class | `src\Editing\WorkbenchContribAdvanced.cs:772` |  |
| `GitHubWindow` | class | `src\Editing\WorkbenchContribAdvanced.cs:928` |  |
| `BrowserViewWindow` | class | `src\Editing\WorkbenchContribAdvanced.cs:1027` |  |
| `WebviewView` | class | `src\Editing\WorkbenchContribAdvanced.cs:1125` |  |
| `CodeComment` | class | `src\Editing\WorkbenchContribCore.cs:786` |  |
| `DapBreakpoint` | class | `src\Editing\WorkbenchContribExtras.cs:57` |  |
| `DapVariable` | class | `src\Editing\WorkbenchContribExtras.cs:79` |  |
| `DapStackFrame` | class | `src\Editing\WorkbenchContribExtras.cs:97` |  |
| `BreakpointDecorator` | class | `src\Editing\WorkbenchContribExtras.cs:835` |  |
| `TaskResult` | class | `src\Editing\WorkbenchContribExtras.cs:949` |  |
| `TaskPickerWindow` | class | `src\Editing\WorkbenchContribExtras.cs:1269` |  |
| `ProblemsPanelEnhanced` | class | `src\Editing\WorkbenchContribExtras.cs:1361` |  |
| `TerminalPanelEnhanced` | class | `src\Editing\WorkbenchContribExtras.cs:1545` |  |
| `DiffEditorWindow` | class | `src\Editing\WorkbenchContribExtras.cs:2375` |  |
| `WebviewWindow` | class | `src\Editing\WorkbenchContribExtras.cs:2605` |  |
| `NotificationCenterWindow` | class | `src\Editing\WorkbenchContribExtras.cs:2839` |  |
| `CommandInfo` | class | `src\Editing\WorkbenchContribExtras.cs:2957` |  |
| `IntegratedTerminal` | class | `src\Editing\WorkbenchContribUI.cs:135` |  |
| `QuickOpenWindow` | class | `src\Editing\WorkbenchContribUI.cs:615` |  |
| `ContextMenuProvider` | class | `src\Editing\WorkbenchFramework.cs:97` |  |
| `EditorToolbar` | class | `src\Editing\WorkbenchFramework.cs:214` |  |
| `ThemeDescriptor` | class | `src\Editing\WorkbenchFramework.cs:381` |  |
| `ExtensionDescriptor` | class | `src\Editing\WorkbenchFramework.cs:462` |  |
| `QuickPickWindow` | class | `src\Editing\WorkbenchFramework.cs:560` |  |
| `EditorLayoutManager` | class | `src\Editing\WorkbenchFramework.cs:760` |  |
| `LocalHistoryInstance` | class | `src\Editing\WorkbenchServices.cs:848` |  |
| `PeekViewWidget` | class | `src\Editing\ZoneWidget.cs:101` |  |
| `HoverPopupController` | class | `src\Editing\ZoneWidget.cs:275` |  |
| `FdclDesignerWindow` | class | `src\Fdcl\FdclDesignerWindow.cs:19` |  |
| `SimpleContentPane` | class | `src\Views\BuiltinPanes.cs:120` |  |
| `SettingsEditorControl` | class | `src\Views\ConfigurationService.cs:181` |  |
| `StatusBarControl` | class | `src\Views\StatusBarService.cs:158` |  |
| `TreeViewPane` | class | `src\Views\TreeViewPane.cs:66` |  |

## 四、零引用私有/内部成员（42，可直接删）

| 成员 | 种类 | 可见性 | 所属 | 位置 | 备注 |
| --- | --- | --- | --- | --- | --- |
| `StopBreakpoints` | 方法 | private | LispIdeCommands | `FreeDebugger\src\AutoCAD\LispIdeCommands.cs:66` | 所属类型（含 partial 分文件）内无出现 |
| `RequestCompileVlx` | 方法 | internal | LispIdeCommands | `FreeDebugger\src\AutoCAD\LispIdeCommands.cs:250` | 本工程内无出现 |
| `RequestEval` | 方法 | internal | LispIdeCommands | `FreeDebugger\src\AutoCAD\LispIdeCommands.cs:281` | 本工程内无出现 |
| `ClearPending` | 方法 | private | LispIdeCommands | `FreeDebugger\src\AutoCAD\LispIdeCommands.cs:310` | 所属类型（含 partial 分文件）内无出现 |
| `MB_ICONWARNING` | 字段 | private | OdclError | `FreeFdclRuntime\src\AutoCAD\OdclCompat.cs:64` | 所属类型（含 partial 分文件）内无出现 |
| `TakeReal` | 方法 | internal | ArgReader | `FreeFdclRuntime\src\AutoCAD\OdclCompat.cs:293` | 本工程内无出现 |
| `TakePoint` | 方法 | internal | ArgReader | `FreeFdclRuntime\src\AutoCAD\OdclCompat.cs:316` | 本工程内无出现 |
| `Has` | 方法 | private | PictureCursor | `FreeFdclRuntime\src\AutoCAD\OdclPictures.cs:115` | 所属类型（含 partial 分文件）内无出现 |
| `TokParameter` | 字段 | private | LspServer | `src\Ai\LspServer.cs:1303` | 所属类型（含 partial 分文件）内无出现 |
| `NxOpenCallRegex` | 字段 | private | CppLanguageService | `src\Cpp\CppLanguageService.cs:89` | 所属类型（含 partial 分文件）内无出现 |
| `_events` | 字段 | private | CSharpDebugger | `src\Debug\CSharpDebugger.cs:112` | 所属类型（含 partial 分文件）内无出现 |
| `_eventsLock` | 字段 | private | CSharpDebugger | `src\Debug\CSharpDebugger.cs:113` | 所属类型（含 partial 分文件）内无出现 |
| `_dropHint` | 字段 | private | DlxDesignerWindow | `src\Dlx\DlxDesignerWindow.cs:48` | 所属类型（含 partial 分文件）内无出现 |
| `AutomationDump` | 方法 | internal | DlxDesignerWindow | `src\Dlx\DlxDesignerWindow.cs:2494` | 本工程内无出现 |
| `AutomationAddBlock` | 方法 | internal | DlxDesignerWindow | `src\Dlx\DlxDesignerWindow.cs:2517` | 本工程内无出现 |
| `_labelColors` | 字段 | private | BookmarkService | `src\Editing\BookmarkSystem.cs:77` | 所属类型（含 partial 分文件）内无出现 |
| `_outputBuffer` | 字段 | private | DapClient | `src\Editing\DebugEnhanced.cs:467` | 所属类型（含 partial 分文件）内无出现 |
| `_compounds` | 字段 | private | DebugConfigurationManager | `src\Editing\DebugModelService.cs:53` | 所属类型（含 partial 分文件）内无出现 |
| `_exceptionBreakpoints` | 字段 | private | DebugModel | `src\Editing\DebugModelService.cs:727` | 所属类型（含 partial 分文件）内无出现 |
| `AddChildren` | 方法 | private | VariableExplorerPanel | `src\Editing\DebugService.cs:155` | 所属类型（含 partial 分文件）内无出现 |
| `SymbolRegex` | 字段 | private | SymbolNavigator | `src\Editing\DebugService.cs:723` | 所属类型（含 partial 分文件）内无出现 |
| `_panOffset` | 字段 | private | DesignerCanvas | `src\Editing\DesignerContrib.cs:632` | 所属类型（含 partial 分文件）内无出现 |
| `_isPanning` | 字段 | private | DesignerCanvas | `src\Editing\DesignerContrib.cs:633` | 所属类型（含 partial 分文件）内无出现 |
| `_panStart` | 字段 | private | DesignerCanvas | `src\Editing\DesignerContrib.cs:634` | 所属类型（含 partial 分文件）内无出现 |
| `_animationDurationMs` | 字段 | private | SmoothScrollEnhancedService | `src\Editing\EditorEnhancedExtras.cs:259` | 所属类型（含 partial 分文件）内无出现 |
| `_isReplacing` | 字段 | private | FindWidget | `src\Editing\FindWidget.cs:203` | 所属类型（含 partial 分文件）内无出现 |
| `BasicReferences` | 方法 | private | RoslynDiagnostics | `src\Editing\RoslynDiagnostics.cs:19` | 所属类型（含 partial 分文件）内无出现 |
| `_durations` | 字段 | private | EditTelemetryService | `src\Editing\WorkbenchContribAdvanced.cs:833` | 所属类型（含 partial 分文件）内无出现 |
| `_breakpointIcon` | 字段 | private | BreakpointDecorator | `src\Editing\WorkbenchContribExtras.cs:845` | 所属类型（含 partial 分文件）内无出现 |
| `NextFreeY` | 方法 | private | FdclStudioWindow | `src\Fdcl\FdclStudioWindow.cs:1951` | 所属类型（含 partial 分文件）内无出现 |
| `CollectExtensionCommands` | 方法 | private | MainWindow | `src\UI\Wpf\MainWindow.ActivityBar.cs:653` | 所属类型（含 partial 分文件）内无出现 |
| `ShowBottomPanel` | 方法 | private | MainWindow | `src\UI\Wpf\MainWindow.ActivityBar.cs:746` | 所属类型（含 partial 分文件）内无出现 |
| `ShowCommandPalette` | 方法 | private | MainWindow | `src\UI\Wpf\MainWindow.Features.cs:756` | 所属类型（含 partial 分文件）内无出现 |
| `_panelPart` | 字段 | private | MainWindow | `src\UI\Wpf\MainWindow.xaml.cs:291` | 所属类型（含 partial 分文件）内无出现 |
| `_breadcrumbBar` | 字段 | private | MainWindow | `src\UI\Wpf\MainWindow.xaml.cs:295` | 所属类型（含 partial 分文件）内无出现 |
| `_stickyScroll` | 字段 | private | MainWindow | `src\UI\Wpf\MainWindow.xaml.cs:296` | 所属类型（含 partial 分文件）内无出现 |
| `_ghostText` | 字段 | private | MainWindow | `src\UI\Wpf\MainWindow.xaml.cs:299` | 所属类型（含 partial 分文件）内无出现 |
| `_hoverCtrl` | 字段 | private | MainWindow | `src\UI\Wpf\MainWindow.xaml.cs:308` | 所属类型（含 partial 分文件）内无出现 |
| `_editorContextMenu` | 字段 | private | MainWindow | `src\UI\Wpf\MainWindow.xaml.cs:309` | 所属类型（含 partial 分文件）内无出现 |
| `_getRoots` | 字段 | private | ProjectTreePane | `src\Views\BuiltinPanes.cs:25` | 所属类型（含 partial 分文件）内无出现 |
| `_getChildren` | 字段 | private | ProjectTreePane | `src\Views\BuiltinPanes.cs:26` | 所属类型（含 partial 分文件）内无出现 |
| `SyncAdorner` | 方法 | private | WpfDesignerWindow | `src\Xaml\WpfDesignerWindow.cs:1421` | 所属类型（含 partial 分文件）内无出现 |

## 五、零引用公开成员（1303，需人工确认是否对外 API）

「按名调用风险」= 所在程序集是 CAD 侧插件（AutoLISP/命令/反射按字符串调用），或名字/所属类带 Command、Lisp、Dcl 字样；标「高」的先别动。

| 成员 | 种类 | 所属 | 位置 | 按名调用风险 |
| --- | --- | --- | --- | --- |
| `ReportException` | 方法 | CadErrorMonitor | `FreeDebugger\src\AutoCAD\CadErrorMonitor.cs:213` | 高 |
| `RequiresAnsi` | 属性 | LispEncodingAdapter | `FreeDebugger\src\AutoCAD\LispEncodingAdapter.cs:48` | 高 |
| `CurrentFunction` | 属性 | LispFrameRuntime | `FreeDebugger\src\AutoCAD\LispFrameRuntime.cs:99` | 高 |
| `BuildCompletionItems` | 方法 | LispAnalyzer | `FreeDebugger\src\Core\LispAnalyzer.cs:184` | 高 |
| `BreakCount` | 属性 | LispInstrumentResult | `FreeDebugger\src\Core\LispBreakpointInstrumenter.cs:60` | 高 |
| `IsBreakableLine` | 方法 | LispBreakpointInstrumenter | `FreeDebugger\src\Core\LispBreakpointInstrumenter.cs:408` | 高 |
| `GetBreakableLineSet` | 方法 | LispBreakpointInstrumenter | `FreeDebugger\src\Core\LispBreakpointInstrumenter.cs:450` | 高 |
| `DecodeCompileResult` | 方法 | LispBridge | `FreeDebugger\src\Core\LispBridge.cs:965` | 高 |
| `IsUsefulCandidate` | 方法 | LispCompiledScanner | `FreeDebugger\src\Core\LispCompiledScanner.cs:51` | 高 |
| `ScanFile` | 方法 | LispCompiledScanner | `FreeDebugger\src\Core\LispCompiledScanner.cs:61` | 高 |
| `BuildAiPrompt` | 方法 | LispDiagnosticExporter | `FreeDebugger\src\Core\LispDiagnosticExporter.cs:209` | 高 |
| `ReadPreviewText` | 方法 | LispFileInspector | `FreeDebugger\src\Core\LispFileInspector.cs:74` | 高 |
| `MaxArgsUnlimited` | 属性 | LispBuiltinFunction | `FreeDebugger\src\Core\LispFunctionDatabase.cs:56` | 高 |
| `DefaultFileName` | 字段 | LispIndexDatabase | `FreeDebugger\src\Core\LispIndexDatabase.cs:30` | 高 |
| `DatabasePath` | 属性 | LispIndexDatabase | `FreeDebugger\src\Core\LispIndexDatabase.cs:45` | 高 |
| `GetStats` | 方法 | LispIndexDatabase | `FreeDebugger\src\Core\LispIndexDatabase.cs:295` | 高 |
| `SessionFile` | 属性 | LispInterpreter | `FreeDebugger\src\Core\LispInterpreter.cs:159` | 高 |
| `PausedLine` | 属性 | LispInterpreter | `FreeDebugger\src\Core\LispInterpreter.cs:160` | 高 |
| `PausedFile` | 属性 | LispInterpreter | `FreeDebugger\src\Core\LispInterpreter.cs:161` | 高 |
| `SetLogBreak` | 方法 | LispInterpreter | `FreeDebugger\src\Core\LispInterpreter.cs:262` | 高 |
| `IsWaitingForStep` | 属性 | LispInterpreter | `FreeDebugger\src\Core\LispInterpreter.cs:312` | 高 |
| `GetLineText` | 方法 | LispParseResult | `FreeDebugger\src\Core\LispParser.cs:189` | 高 |
| `CreateFromFolder` | 方法 | LispProject | `FreeDebugger\src\Core\LispProject.cs:373` | 高 |
| `ReloadSnippets` | 方法 | LispSnippetProvider | `FreeDebugger\src\Core\LispSnippetProvider.cs:131` | 高 |
| `ScanFolder` | 方法 | LispWorkspaceIndex | `FreeDebugger\src\Core\LispWorkspaceIndex.cs:233` | 高 |
| `ContainsDefinition` | 方法 | LispWorkspaceIndex | `FreeDebugger\src\Core\LispWorkspaceIndex.cs:321` | 高 |
| `DescribeDuplicates` | 方法 | LispWorkspaceIndex | `FreeDebugger\src\Core\LispWorkspaceIndex.cs:327` | 高 |
| `IsBusy` | 属性 | LispDebuggerForm | `FreeDebugger\src\UI\LispDebuggerForm.cs:223` | 高 |
| `NotifyClosed` | 方法 | LispDebuggerForm | `FreeDebugger\src\UI\LispDebuggerForm.cs:899` | 高 |
| `NotifyClose` | 方法 | FdclFormHost | `FreeFdclRuntime\src\AutoCAD\FdclFormHost.cs:203` | 高 |
| `SupportedNames` | 方法 | FdclKeyBinding | `FreeFdclRuntime\src\AutoCAD\FdclKeyBinding.cs:356` | 高 |
| `PropText` | 方法 | Node | `FreeFdclRuntime\src\AutoCAD\OdclArchiveReader.cs:45` | 高 |
| `PropNumber` | 方法 | Node | `FreeFdclRuntime\src\AutoCAD\OdclArchiveReader.cs:51` | 高 |
| `PTabsCaption` | 字段 | OdclArchiveReader | `FreeFdclRuntime\src\AutoCAD\OdclArchiveReader.cs:78` | 高 |
| `PAlternatingColor` | 字段 | OdclArchiveReader | `FreeFdclRuntime\src\AutoCAD\OdclArchiveReader.cs:78` | 高 |
| `ToImageSource` | 方法 | OdclPictures | `FreeFdclRuntime\src\AutoCAD\OdclPictures.cs:348` | 高 |
| `NeedsQuote` | 方法 | DclSyntax | `FreeFdclRuntime\src\Dcl\DclModel.cs:451` | 高 |
| `IsBoxed` | 方法 | DclTileTypes | `FreeFdclRuntime\src\Dcl\DclTileTypes.cs:128` | 高 |
| `ClassicFontName` | 字段 | FdclDefaults | `FreeFdclRuntime\src\Fdcl\FdclDefaults.cs:19` | 高 |
| `ClassicFontSize` | 字段 | FdclDefaults | `FreeFdclRuntime\src\Fdcl\FdclDefaults.cs:22` | 高 |
| `CategoryOf` | 方法 | FdclDefaults | `FreeFdclRuntime\src\Fdcl\FdclDefaults.cs:68` | 高 |
| `ColorValue` | 属性 | FdclProperty | `FreeFdclRuntime\src\Fdcl\FdclModel.cs:120` | 高 |
| `IsShowing` | 属性 | FdclRuntime | `FreeFdclRuntime\src\Fdcl\FdclRuntime.cs:38` | 高 |
| `ShowModeless` | 方法 | FdclRuntime | `FreeFdclRuntime\src\Fdcl\FdclRuntime.cs:57` | 高 |
| `GetTileString` | 方法 | FdclRuntime | `FreeFdclRuntime\src\Fdcl\FdclRuntime.cs:352` | 高 |
| `GetTileBool` | 方法 | FdclRuntime | `FreeFdclRuntime\src\Fdcl\FdclRuntime.cs:359` | 高 |
| `GetTileDouble` | 方法 | FdclRuntime | `FreeFdclRuntime\src\Fdcl\FdclRuntime.cs:365` | 高 |
| `SetTileEnabled` | 方法 | FdclRuntime | `FreeFdclRuntime\src\Fdcl\FdclRuntime.cs:423` | 高 |
| `SetTileVisible` | 方法 | FdclRuntime | `FreeFdclRuntime\src\Fdcl\FdclRuntime.cs:430` | 高 |
| `CurrentName` | 属性 | FdclSharedTheme | `FreeFdclRuntime\src\Fdcl\FdclSharedTheme.cs:27` | 高 |
| `MaxInputTokens` | 属性 | LanguageModelChatMetadata | `src\Ai\LanguageModelService.cs:66` | 低 |
| `UnregisterProvider` | 方法 | LanguageModelService | `src\Ai\LanguageModelService.cs:128` | 低 |
| `GetModelsAsync` | 方法 | LanguageModelService | `src\Ai\LanguageModelService.cs:135` | 低 |
| `ToolTraces` | 属性 | ChatResponse | `src\Ai\LanguageModelService.cs:259` | 低 |
| `Sessions` | 属性 | ChatService | `src\Ai\LanguageModelService.cs:362` | 低 |
| `CreateSession` | 方法 | ChatService | `src\Ai\LanguageModelService.cs:365` | 低 |
| `DeleteSession` | 方法 | ChatService | `src\Ai\LanguageModelService.cs:375` | 低 |
| `BuildCompletionItems` | 方法 | LispAnalyzer | `src\Core\LispAnalyzer.cs:184` | 低 |
| `BreakCount` | 属性 | LispInstrumentResult | `src\Core\LispBreakpointInstrumenter.cs:60` | 低 |
| `IsBreakableLine` | 方法 | LispBreakpointInstrumenter | `src\Core\LispBreakpointInstrumenter.cs:413` | 低 |
| `GetBreakableLineSet` | 方法 | LispBreakpointInstrumenter | `src\Core\LispBreakpointInstrumenter.cs:455` | 低 |
| `DecodeCompileResult` | 方法 | LispBridge | `src\Core\LispBridge.cs:966` | 低 |
| `IsUsefulCandidate` | 方法 | LispCompiledScanner | `src\Core\LispCompiledScanner.cs:51` | 低 |
| `ScanFile` | 方法 | LispCompiledScanner | `src\Core\LispCompiledScanner.cs:61` | 低 |
| `BuildAiPrompt` | 方法 | LispDiagnosticExporter | `src\Core\LispDiagnosticExporter.cs:209` | 低 |
| `ReadPreviewText` | 方法 | LispFileInspector | `src\Core\LispFileInspector.cs:74` | 低 |
| `MaxArgsUnlimited` | 属性 | LispBuiltinFunction | `src\Core\LispFunctionDatabase.cs:56` | 低 |
| `LoadedPlugins` | 属性 | LispPluginManager | `src\Core\LispIdePlugin.cs:156` | 低 |
| `ShutdownAll` | 方法 | LispPluginManager | `src\Core\LispIdePlugin.cs:393` | 低 |
| `DefaultFileName` | 字段 | LispIndexDatabase | `src\Core\LispIndexDatabase.cs:30` | 低 |
| `DatabasePath` | 属性 | LispIndexDatabase | `src\Core\LispIndexDatabase.cs:45` | 低 |
| `GetStats` | 方法 | LispIndexDatabase | `src\Core\LispIndexDatabase.cs:295` | 低 |
| `SessionFile` | 属性 | LispInterpreter | `src\Core\LispInterpreter.cs:188` | 低 |
| `PausedLine` | 属性 | LispInterpreter | `src\Core\LispInterpreter.cs:189` | 低 |
| `PausedFile` | 属性 | LispInterpreter | `src\Core\LispInterpreter.cs:190` | 低 |
| `SetLogBreak` | 方法 | LispInterpreter | `src\Core\LispInterpreter.cs:292` | 低 |
| `IsWaitingForStep` | 属性 | LispInterpreter | `src\Core\LispInterpreter.cs:342` | 低 |
| `GetLineText` | 方法 | LispParseResult | `src\Core\LispParser.cs:189` | 低 |
| `CreateFromFolder` | 方法 | LispProject | `src\Core\LispProject.cs:373` | 低 |
| `ReloadSnippets` | 方法 | LispSnippetProvider | `src\Core\LispSnippetProvider.cs:131` | 低 |
| `ScanFolder` | 方法 | LispWorkspaceIndex | `src\Core\LispWorkspaceIndex.cs:233` | 低 |
| `ContainsDefinition` | 方法 | LispWorkspaceIndex | `src\Core\LispWorkspaceIndex.cs:321` | 低 |
| `DescribeDuplicates` | 方法 | LispWorkspaceIndex | `src\Core\LispWorkspaceIndex.cs:327` | 低 |
| `ExtraKeywords` | 属性 | VlrEventCatalog | `src\Core\VlrEventCatalog.cs:40` | 低 |
| `Suggest` | 方法 | VlrEventCatalog | `src\Core\VlrEventCatalog.cs:88` | 低 |
| `StartAutoCad` | 方法 | CppBuildService | `src\Cpp\CppBuildService.cs:446` | 低 |
| `StartNx` | 方法 | CppBuildService | `src\Cpp\CppBuildService.cs:541` | 低 |
| `NeedsQuote` | 方法 | DclSyntax | `src\Dcl\DclModel.cs:451` | 低 |
| `IsBoxed` | 方法 | DclTileTypes | `src\Dcl\DclTileTypes.cs:128` | 低 |
| `SetTileEnabled` | 方法 | OpenDclBridge | `src\Dcl\OpenDclBridge.cs:118` | 低 |
| `SetTileVisible` | 方法 | OpenDclBridge | `src\Dcl\OpenDclBridge.cs:128` | 低 |
| `ExtendedAttrNames` | 字段 | OpenDclControls | `src\Dcl\OpenDclBridge.cs:419` | 低 |
| `Verified` | 字段 | BreakpointSpec | `src\Debug\CSharpDebugger.cs:17` | 低 |
| `IsLogOnly` | 属性 | BreakpointArg | `src\Debug\CSharpDebugger.cs:29` | 低 |
| `FrameName` | 字段 | DebugStopEventArgs | `src\Debug\CSharpDebugger.cs:39` | 低 |
| `FindRunningHostPid` | 方法 | CSharpPluginDebugger | `src\Debug\CSharpPluginDebugger.cs:248` | 低 |
| `WaitForHostWindow` | 方法 | CSharpPluginDebugger | `src\Debug\CSharpPluginDebugger.cs:273` | 低 |
| `CanExecuteChanged` | 事件 | RelayCommand | `src\Dlx\DlxDesignerWindow.cs:147` | 高 |
| `Sname` | 属性 | DlxProperty | `src\Dlx\DlxModel.cs:43` | 低 |
| `LinuxKey` | 属性 | EnhancedKeybindingItem | `src\Editing\AccessibilityI18nEnhanced.cs:29` | 低 |
| `Chord` | 属性 | ResolvedKeybinding | `src\Editing\AccessibilityI18nEnhanced.cs:40` | 低 |
| `SecondChord` | 属性 | KeyChord | `src\Editing\AccessibilityI18nEnhanced.cs:56` | 低 |
| `GetKeybindingsForCommand` | 方法 | KeybindingService | `src\Editing\AccessibilityI18nEnhanced.cs:181` | 高 |
| `GetAllKeybindings` | 方法 | KeybindingService | `src\Editing\AccessibilityI18nEnhanced.cs:185` | 低 |
| `ExportToJson` | 方法 | KeybindingService | `src\Editing\AccessibilityI18nEnhanced.cs:188` | 低 |
| `IsScreenReaderEnabled` | 属性 | AccessibilityEnhancedService | `src\Editing\AccessibilityI18nEnhanced.cs:230` | 低 |
| `ScreenReaderName` | 属性 | AccessibilityEnhancedService | `src\Editing\AccessibilityI18nEnhanced.cs:231` | 低 |
| `TabFocusMode` | 属性 | AccessibilityEnhancedService | `src\Editing\AccessibilityI18nEnhanced.cs:233` | 低 |
| `SetScreenReaderOptimized` | 方法 | AccessibilityEnhancedService | `src\Editing\AccessibilityI18nEnhanced.cs:249` | 低 |
| `DescribeEditorState` | 方法 | AccessibilityEnhancedService | `src\Editing\AccessibilityI18nEnhanced.cs:256` | 低 |
| `DescribeSearchResults` | 方法 | AccessibilityEnhancedService | `src\Editing\AccessibilityI18nEnhanced.cs:263` | 低 |
| `CurrentLanguage` | 属性 | NlsService | `src\Editing\AccessibilityI18nEnhanced.cs:282` | 低 |
| `SetLocale` | 方法 | NlsService | `src\Editing\AccessibilityI18nEnhanced.cs:397` | 低 |
| `GetSupportedLanguages` | 方法 | NlsService | `src\Editing\AccessibilityI18nEnhanced.cs:405` | 低 |
| `LoadTranslations` | 方法 | NlsService | `src\Editing\AccessibilityI18nEnhanced.cs:414` | 低 |
| `ReviewLineAsync` | 方法 | AiCodeReviewer | `src\Editing\AiServices.cs:88` | 低 |
| `SuggestRefactoringAsync` | 方法 | AiRefactoringAdvisor | `src\Editing\AiServices.cs:103` | 低 |
| `GetAvailableRefactorings` | 方法 | AiRefactoringAdvisor | `src\Editing\AiServices.cs:109` | 低 |
| `GenerateReadmeAsync` | 方法 | AiDocGenerator | `src\Editing\AiServices.cs:122` | 低 |
| `GenerateApiDocAsync` | 方法 | AiDocGenerator | `src\Editing\AiServices.cs:123` | 低 |
| `ExplainErrorAsync` | 方法 | AiErrorExplainer | `src\Editing\AiServices.cs:137` | 低 |
| `GenerateTestsAsync` | 方法 | AiTestGenerator | `src\Editing\AiServices.cs:155` | 低 |
| `SetActiveFile` | 方法 | AiChatContextManager | `src\Editing\AiServices.cs:180` | 低 |
| `SetSelection` | 方法 | AiChatContextManager | `src\Editing\AiServices.cs:181` | 低 |
| `GetMessages` | 方法 | AiChatContextManager | `src\Editing\AiServices.cs:183` | 低 |
| `SaveSession` | 方法 | AiSessionStore | `src\Editing\AiServices.cs:198` | 低 |
| `LoadSession` | 方法 | AiSessionStore | `src\Editing\AiServices.cs:199` | 低 |
| `ListSessions` | 方法 | AiSessionStore | `src\Editing\AiServices.cs:200` | 低 |
| `DeleteSession` | 方法 | AiSessionStore | `src\Editing\AiServices.cs:201` | 低 |
| `RequestCompletion` | 方法 | CopilotInlineCompletion | `src\Editing\AiServices.cs:222` | 低 |
| `GetPendingCompletion` | 方法 | CopilotInlineCompletion | `src\Editing\AiServices.cs:231` | 低 |
| `AcceptCompletion` | 方法 | CopilotInlineCompletion | `src\Editing\AiServices.cs:232` | 低 |
| `DismissCompletion` | 方法 | CopilotInlineCompletion | `src\Editing\AiServices.cs:233` | 低 |
| `SemanticSearchAsync` | 方法 | SemanticCodeSearch | `src\Editing\AiServices.cs:255` | 低 |
| `RegisterTool` | 方法 | McpProtocolEnhancer | `src\Editing\AiServices.cs:286` | 低 |
| `UnregisterTool` | 方法 | McpProtocolEnhancer | `src\Editing\AiServices.cs:287` | 低 |
| `SerializeToolsList` | 方法 | McpProtocolEnhancer | `src\Editing\AiServices.cs:289` | 低 |
| `ExecuteWithToolsAsync` | 方法 | AiToolChain | `src\Editing\AiServices.cs:303` | 低 |
| `ExplainAsync` | 方法 | AiCodeExplainer | `src\Editing\AiServices.cs:326` | 低 |
| `ExplainLineByLineAsync` | 方法 | AiCodeExplainer | `src\Editing\AiServices.cs:332` | 低 |
| `GenerateCommitMessageAsync` | 方法 | AiCommitGenerator | `src\Editing\AiServices.cs:348` | 低 |
| `TranslateAsync` | 方法 | AiCodeTranslator | `src\Editing\AiServices.cs:364` | 低 |
| `GenerateRegexAsync` | 方法 | AiRegexGenerator | `src\Editing\AiServices.cs:380` | 低 |
| `AnalyzeAsync` | 方法 | AiPerformanceAnalyzer | `src\Editing\AiServices.cs:398` | 低 |
| `ScanAsync` | 方法 | AiSecurityScanner | `src\Editing\AiServices.cs:418` | 低 |
| `SuggestNamesAsync` | 方法 | AiVariableNamer | `src\Editing\AiServices.cs:436` | 低 |
| `AnalyzeAsync` | 方法 | AiComplexityAnalyzer | `src\Editing\AiServices.cs:454` | 低 |
| `OutdatedDependencies` | 属性 | AiDependencyInfo | `src\Editing\AiServices.cs:465` | 低 |
| `AnalyzeAsync` | 方法 | AiDependencyAnalyzer | `src\Editing\AiServices.cs:472` | 低 |
| `SummarizeAsync` | 方法 | AiCodeSummarizer | `src\Editing\AiServices.cs:490` | 低 |
| `GenerateCodeAsync` | 方法 | AiNaturalLanguageCoder | `src\Editing\AiServices.cs:506` | 低 |
| `BatchReviewAsync` | 方法 | AiBatchProcessor | `src\Editing\AiServices.cs:583` | 低 |
| `BatchDocumentAsync` | 方法 | AiBatchProcessor | `src\Editing\AiServices.cs:599` | 低 |
| `GetCompletions` | 方法 | ArxCppLanguageService | `src\Editing\AutoCADContrib.cs:32` | 低 |
| `GetAllClasses` | 方法 | ArxApiIntelliSense | `src\Editing\AutoCADContrib.cs:117` | 低 |
| `GetApi` | 方法 | ArxApiIntelliSense | `src\Editing\AutoCADContrib.cs:118` | 低 |
| `GetCommands` | 方法 | ArxCommandRegistrar | `src\Editing\AutoCADContrib.cs:137` | 高 |
| `GenerateRegistrationCode` | 方法 | ArxCommandRegistrar | `src\Editing\AutoCADContrib.cs:138` | 高 |
| `IndexDirectory` | 方法 | ArxHeaderIndex | `src\Editing\AutoCADContrib.cs:164` | 低 |
| `FindClass` | 方法 | ArxHeaderIndex | `src\Editing\AutoCADContrib.cs:175` | 高 |
| `SearchClasses` | 方法 | ArxHeaderIndex | `src\Editing\AutoCADContrib.cs:176` | 低 |
| `ClassCount` | 属性 | ArxHeaderIndex | `src\Editing\AutoCADContrib.cs:177` | 低 |
| `BaseClass` | 属性 | CadEntityNode | `src\Editing\AutoCADContrib.cs:184` | 低 |
| `GetAllEntityTypes` | 方法 | CadEntityTree | `src\Editing\AutoCADContrib.cs:215` | 低 |
| `FindEntity` | 方法 | CadEntityTree | `src\Editing\AutoCADContrib.cs:217` | 低 |
| `DetectAutoCAD` | 方法 | AutoCadCommandDispatcher | `src\Editing\AutoCADContrib.cs:234` | 高 |
| `SendLispExpression` | 方法 | AutoCadCommandDispatcher | `src\Editing\AutoCADContrib.cs:236` | 高 |
| `Purge` | 方法 | AutoCadCommandDispatcher | `src\Editing\AutoCADContrib.cs:239` | 高 |
| `ParseDxf` | 方法 | DxfParser | `src\Editing\AutoCADContrib.cs:254` | 低 |
| `GenerateLispFromEntities` | 方法 | DxfParser | `src\Editing\AutoCADContrib.cs:279` | 高 |
| `GenerateArxProjectTemplate` | 方法 | ArxBuildService | `src\Editing\AutoCADContrib.cs:340` | 低 |
| `GenerateArxFromLisp` | 方法 | LispArxInteropBridge | `src\Editing\AutoCADContrib.cs:380` | 高 |
| `GenerateLispFromArx` | 方法 | LispArxInteropBridge | `src\Editing\AutoCADContrib.cs:397` | 高 |
| `GenerateLispFunctionWrapper` | 方法 | LispArxInteropBridge | `src\Editing\AutoCADContrib.cs:412` | 高 |
| `IsPlotted` | 属性 | CadLayer | `src\Editing\AutoCADContrib.cs:433` | 低 |
| `GetLayers` | 方法 | CadLayerManager | `src\Editing\AutoCADContrib.cs:442` | 低 |
| `AddLayer` | 方法 | CadLayerManager | `src\Editing\AutoCADContrib.cs:443` | 低 |
| `RemoveLayer` | 方法 | CadLayerManager | `src\Editing\AutoCADContrib.cs:444` | 低 |
| `SetLayerColor` | 方法 | CadLayerManager | `src\Editing\AutoCADContrib.cs:446` | 低 |
| `SetLayerOn` | 方法 | CadLayerManager | `src\Editing\AutoCADContrib.cs:447` | 低 |
| `SetLayerFrozen` | 方法 | CadLayerManager | `src\Editing\AutoCADContrib.cs:448` | 低 |
| `SetLayerLocked` | 方法 | CadLayerManager | `src\Editing\AutoCADContrib.cs:449` | 低 |
| `GenerateLayerLisp` | 方法 | CadLayerManager | `src\Editing\AutoCADContrib.cs:450` | 高 |
| `BasePointX` | 属性 | CadBlockDef | `src\Editing\AutoCADContrib.cs:457` | 低 |
| `BasePointY` | 属性 | CadBlockDef | `src\Editing\AutoCADContrib.cs:457` | 低 |
| `Entities` | 属性 | CadBlockDef | `src\Editing\AutoCADContrib.cs:457` | 低 |
| `RemoveBlock` | 方法 | CadBlockManager | `src\Editing\AutoCADContrib.cs:467` | 低 |
| `GetBlocks` | 方法 | CadBlockManager | `src\Editing\AutoCADContrib.cs:468` | 低 |
| `GenerateBlockInsertLisp` | 方法 | CadBlockManager | `src\Editing\AutoCADContrib.cs:470` | 高 |
| `ZAxis` | 属性 | CadUcs | `src\Editing\AutoCADContrib.cs:478` | 低 |
| `AddUcs` | 方法 | CadCoordinateSystemManager | `src\Editing\AutoCADContrib.cs:487` | 低 |
| `GetUcsList` | 方法 | CadCoordinateSystemManager | `src\Editing\AutoCADContrib.cs:488` | 低 |
| `GetUcs` | 方法 | CadCoordinateSystemManager | `src\Editing\AutoCADContrib.cs:489` | 低 |
| `TransformPoint` | 方法 | CadCoordinateSystemManager | `src\Editing\AutoCADContrib.cs:490` | 低 |
| `GenerateUcsLisp` | 方法 | CadCoordinateSystemManager | `src\Editing\AutoCADContrib.cs:495` | 高 |
| `CircleArea` | 方法 | CadGeometryCalculator | `src\Editing\AutoCADContrib.cs:508` | 低 |
| `CirclePerimeter` | 方法 | CadGeometryCalculator | `src\Editing\AutoCADContrib.cs:509` | 低 |
| `PolygonArea` | 方法 | CadGeometryCalculator | `src\Editing\AutoCADContrib.cs:510` | 低 |
| `PointInPolygon` | 方法 | CadGeometryCalculator | `src\Editing\AutoCADContrib.cs:513` | 低 |
| `RotatePoint` | 方法 | CadGeometryCalculator | `src\Editing\AutoCADContrib.cs:514` | 低 |
| `GetLinetypes` | 方法 | CadLinetypeManager | `src\Editing\AutoCADContrib.cs:528` | 低 |
| `AddLinetype` | 方法 | CadLinetypeManager | `src\Editing\AutoCADContrib.cs:529` | 低 |
| `GenerateLinetypesLisp` | 方法 | CadLinetypeManager | `src\Editing\AutoCADContrib.cs:530` | 高 |
| `GetPatterns` | 方法 | CadHatchManager | `src\Editing\AutoCADContrib.cs:545` | 低 |
| `GenerateHatchLisp` | 方法 | CadHatchManager | `src\Editing\AutoCADContrib.cs:546` | 高 |
| `DimScale` | 属性 | CadDimStyle | `src\Editing\AutoCADContrib.cs:553` | 低 |
| `DimTxsty` | 属性 | CadDimStyle | `src\Editing\AutoCADContrib.cs:553` | 低 |
| `DimUnit` | 属性 | CadDimStyle | `src\Editing\AutoCADContrib.cs:553` | 低 |
| `DimDec` | 属性 | CadDimStyle | `src\Editing\AutoCADContrib.cs:553` | 低 |
| `DimLunit` | 属性 | CadDimStyle | `src\Editing\AutoCADContrib.cs:553` | 低 |
| `DimTol` | 属性 | CadDimStyle | `src\Editing\AutoCADContrib.cs:553` | 低 |
| `GetStyles` | 方法 | CadDimStyleManager | `src\Editing\AutoCADContrib.cs:561` | 低 |
| `AddStyle` | 方法 | CadDimStyleManager | `src\Editing\AutoCADContrib.cs:562` | 低 |
| `GenerateDimStyleLisp` | 方法 | CadDimStyleManager | `src\Editing\AutoCADContrib.cs:563` | 高 |
| `IsVertical` | 属性 | CadTextStyle | `src\Editing\AutoCADContrib.cs:570` | 低 |
| `GetStyles` | 方法 | CadTextStyleManager | `src\Editing\AutoCADContrib.cs:578` | 低 |
| `AddStyle` | 方法 | CadTextStyleManager | `src\Editing\AutoCADContrib.cs:579` | 低 |
| `GenerateTextStyleLisp` | 方法 | CadTextStyleManager | `src\Editing\AutoCADContrib.cs:580` | 高 |
| `AddToSet` | 方法 | CadSelectionSet | `src\Editing\AutoCADContrib.cs:595` | 低 |
| `ClearSet` | 方法 | CadSelectionSet | `src\Editing\AutoCADContrib.cs:596` | 低 |
| `GetSetEntities` | 方法 | CadSelectionSet | `src\Editing\AutoCADContrib.cs:597` | 低 |
| `DeleteSet` | 方法 | CadSelectionSet | `src\Editing\AutoCADContrib.cs:598` | 低 |
| `GetSetNames` | 方法 | CadSelectionSet | `src\Editing\AutoCADContrib.cs:599` | 低 |
| `GenerateSsGetLisp` | 方法 | CadSelectionSet | `src\Editing\AutoCADContrib.cs:600` | 高 |
| `GenerateSsAddLisp` | 方法 | CadSelectionSet | `src\Editing\AutoCADContrib.cs:601` | 高 |
| `RunScript` | 方法 | CadScriptRunner | `src\Editing\AutoCADContrib.cs:672` | 低 |
| `RunLispFile` | 方法 | CadScriptRunner | `src\Editing\AutoCADContrib.cs:678` | 高 |
| `RunBatchCommands` | 方法 | CadScriptRunner | `src\Editing\AutoCADContrib.cs:684` | 高 |
| `PlotArea` | 属性 | CadPlotConfig | `src\Editing\AutoCADContrib.cs:694` | 低 |
| `GeneratePlotLisp` | 方法 | CadPlotManager | `src\Editing\AutoCADContrib.cs:701` | 高 |
| `GetAvailablePrinters` | 方法 | CadPlotManager | `src\Editing\AutoCADContrib.cs:702` | 低 |
| `GetViewports` | 方法 | CadViewportManager | `src\Editing\AutoCADContrib.cs:717` | 低 |
| `AddViewport` | 方法 | CadViewportManager | `src\Editing\AutoCADContrib.cs:718` | 低 |
| `SetViewportScale` | 方法 | CadViewportManager | `src\Editing\AutoCADContrib.cs:719` | 低 |
| `LockViewport` | 方法 | CadViewportManager | `src\Editing\AutoCADContrib.cs:720` | 低 |
| `CreateText` | 方法 | ArxEntityWrapper | `src\Editing\AutoCADContrib.cs:741` | 低 |
| `ToDxfRepresentation` | 方法 | ArxEntityWrapper | `src\Editing\AutoCADContrib.cs:743` | 低 |
| `SetMarksFile` | 方法 | BookmarkService | `src\Editing\BookmarkSystem.cs:93` | 低 |
| `ClearBookmarks` | 方法 | BookmarkService | `src\Editing\BookmarkSystem.cs:147` | 低 |
| `NextBookmark` | 方法 | BookmarkService | `src\Editing\BookmarkSystem.cs:178` | 低 |
| `PreviousBookmark` | 方法 | BookmarkService | `src\Editing\BookmarkSystem.cs:199` | 低 |
| `GetGlyph` | 方法 | BookmarkMarginRenderer | `src\Editing\BookmarkSystem.cs:275` | 低 |
| `Draw` | 方法 | BracketHighlightRenderer | `src\Editing\BracketHighlightRenderer.cs:92` | 低 |
| `DisabledReason` | 属性 | CodeActionItem | `src\Editing\CodeActionLightbulb.cs:26` | 低 |
| `Lightbulb` | 属性 | CodeActionLightbulbController | `src\Editing\CodeActionLightbulb.cs:192` | 低 |
| `SetProvider` | 方法 | CodeActionLightbulbController | `src\Editing\CodeActionLightbulb.cs:203` | 低 |
| `IsLogOnly` | 属性 | BreakpointInfo | `src\Editing\CodeEditor.cs:87` | 低 |
| `ClearRuntimeErrorLine` | 方法 | CodeEditor | `src\Editing\CodeEditor.cs:672` | 低 |
| `SelectToMatchingBracket` | 方法 | CodeEditor | `src\Editing\CodeEditor.cs:1197` | 低 |
| `ClearBookmarks` | 方法 | CodeEditor | `src\Editing\CodeEditor.cs:1898` | 低 |
| `GetFoldState` | 方法 | CodeEditor | `src\Editing\CodeEditor.cs:2308` | 低 |
| `ApplyFoldState` | 方法 | CodeEditor | `src\Editing\CodeEditor.cs:2326` | 低 |
| `Draw` | 方法 | ColorDecorationRenderer | `src\Editing\ColorDecorator.cs:224` | 低 |
| `AddDocument` | 方法 | CSharpSemanticService | `src\Editing\CSharpLanguageService.cs:81` | 低 |
| `RemoveDocument` | 方法 | CSharpSemanticService | `src\Editing\CSharpLanguageService.cs:92` | 低 |
| `FindAllDefinitions` | 方法 | CSharpGoToDefinition | `src\Editing\CSharpLanguageService.cs:149` | 低 |
| `ComputeRenames` | 方法 | CSharpRename | `src\Editing\CSharpLanguageService.cs:230` | 低 |
| `ApplyRenames` | 方法 | CSharpRename | `src\Editing\CSharpLanguageService.cs:257` | 低 |
| `GetTokenColor` | 方法 | CSharpSemanticTokens | `src\Editing\CSharpLanguageService.cs:407` | 低 |
| `NewLineBeforeBrace` | 属性 | CSharpFormatter | `src\Editing\CSharpLanguageService.cs:500` | 低 |
| `AlignBlocks` | 属性 | CSharpFormatter | `src\Editing\CSharpLanguageService.cs:501` | 低 |
| `FormatRange` | 方法 | CSharpFormatter | `src\Editing\CSharpLanguageService.cs:538` | 低 |
| `EnableIndexHints` | 属性 | CSharpInlayHints | `src\Editing\CSharpLanguageService.cs:566` | 低 |
| `GetProjects` | 方法 | CSharpProjectSystem | `src\Editing\CSharpLanguageService.cs:719` | 低 |
| `LoadFromSln` | 方法 | CSharpProjectSystem | `src\Editing\CSharpLanguageService.cs:760` | 低 |
| `GetAllSourceFiles` | 方法 | CSharpProjectSystem | `src\Editing\CSharpLanguageService.cs:784` | 低 |
| `IndexFile` | 方法 | CSharpWorkspaceIndex | `src\Editing\CSharpLanguageService.cs:800` | 低 |
| `SymbolCount` | 属性 | CSharpWorkspaceIndex | `src\Editing\CSharpLanguageService.cs:824` | 低 |
| `ProvideHover` | 方法 | CSharpHoverProvider | `src\Editing\CSharpLanguageService.cs:834` | 低 |
| `GetCompletions` | 方法 | CSharpCompletionProvider | `src\Editing\CSharpLanguageService.cs:909` | 低 |
| `ProvideCodeLenses` | 方法 | CSharpCodeLensProvider | `src\Editing\CSharpLanguageService.cs:953` | 低 |
| `InspectAssembly` | 方法 | DotNetReflectionInspector | `src\Editing\CSharpLanguageService.cs:1078` | 低 |
| `ListLoadedAssemblies` | 方法 | DotNetReflectionInspector | `src\Editing\CSharpLanguageService.cs:1086` | 低 |
| `GetFrameworkAssemblies` | 方法 | DotNetReferenceManager | `src\Editing\CSharpLanguageService.cs:1114` | 低 |
| `AddReferenceToProject` | 方法 | DotNetReferenceManager | `src\Editing\CSharpLanguageService.cs:1116` | 低 |
| `ExpandSnippet` | 方法 | CSharpSnippetProvider | `src\Editing\CSharpLanguageService.cs:1169` | 低 |
| `GetCurrentSession` | 方法 | DebugService | `src\Editing\DebugContrib.cs:112` | 低 |
| `GetLenses` | 方法 | CodeLensController | `src\Editing\DebugContrib.cs:309` | 低 |
| `SetTokens` | 方法 | SemanticTokensService | `src\Editing\DebugContrib.cs:411` | 低 |
| `OnKeybindingChanged` | 属性 | KeybindingsService | `src\Editing\DebugContrib.cs:605` | 低 |
| `HandleKey` | 方法 | KeybindingsService | `src\Editing\DebugContrib.cs:613` | 低 |
| `AutoSaveDelay` | 属性 | FilesService | `src\Editing\DebugContrib.cs:668` | 低 |
| `WatchFile` | 方法 | FilesService | `src\Editing\DebugContrib.cs:694` | 低 |
| `UnwatchFile` | 方法 | FilesService | `src\Editing\DebugContrib.cs:709` | 低 |
| `MoveFile` | 方法 | FilesService | `src\Editing\DebugContrib.cs:715` | 低 |
| `CopyFile` | 方法 | FilesService | `src\Editing\DebugContrib.cs:717` | 低 |
| `DetectUrls` | 方法 | UrlOpenerService | `src\Editing\DebugContrib.cs:733` | 低 |
| `OpenUrl` | 方法 | UrlOpenerService | `src\Editing\DebugContrib.cs:740` | 低 |
| `OpenInBrowser` | 方法 | ExternalUriOpenerService | `src\Editing\DebugContrib.cs:754` | 低 |
| `OpenInExplorer` | 方法 | ExternalUriOpenerService | `src\Editing\DebugContrib.cs:755` | 低 |
| `ExpandAbbreviation` | 方法 | EmmetService | `src\Editing\DebugContrib.cs:950` | 低 |
| `Translate` | 方法 | LocalizationService | `src\Editing\DebugContrib.cs:1007` | 低 |
| `SetLocale` | 方法 | LocalizationService | `src\Editing\DebugContrib.cs:1013` | 低 |
| `GetAvailableLocales` | 方法 | LocalizationService | `src\Editing\DebugContrib.cs:1014` | 低 |
| `FindByPrefix` | 方法 | SnippetsService | `src\Editing\DebugContrib.cs:1054` | 低 |
| `AddSnippet` | 方法 | SnippetsService | `src\Editing\DebugContrib.cs:1055` | 低 |
| `RemoveSnippet` | 方法 | SnippetsService | `src\Editing\DebugContrib.cs:1056` | 低 |
| `TabFocusMode` | 属性 | AccessibilityService | `src\Editing\DebugContrib.cs:1136` | 低 |
| `AnnouncementDelay` | 属性 | AccessibilityService | `src\Editing\DebugContrib.cs:1137` | 低 |
| `AnnounceCursorChange` | 方法 | AccessibilityService | `src\Editing\DebugContrib.cs:1147` | 低 |
| `ToggleScreenReaderMode` | 方法 | AccessibilityService | `src\Editing\DebugContrib.cs:1155` | 低 |
| `EvaluateAsync` | 方法 | DebugConsoleEnhancedService | `src\Editing\DebugEnhanced.cs:71` | 低 |
| `NavigateHistoryUp` | 方法 | DebugConsoleEnhancedService | `src\Editing\DebugEnhanced.cs:179` | 低 |
| `NavigateHistoryDown` | 方法 | DebugConsoleEnhancedService | `src\Editing\DebugEnhanced.cs:187` | 低 |
| `ReferenceId` | 属性 | VariableInspectorNode | `src\Editing\DebugEnhanced.cs:214` | 低 |
| `BuildVariableTree` | 方法 | VariableInspectorService | `src\Editing\DebugEnhanced.cs:226` | 低 |
| `ExpandVariable` | 方法 | VariableInspectorService | `src\Editing\DebugEnhanced.cs:254` | 低 |
| `FrameId` | 属性 | CallStackFrame | `src\Editing\DebugEnhanced.cs:277` | 低 |
| `SourceAvailable` | 属性 | CallStackFrame | `src\Editing\DebugEnhanced.cs:283` | 低 |
| `DisplayText` | 属性 | CallStackFrame | `src\Editing\DebugEnhanced.cs:284` | 低 |
| `UpdateFrames` | 方法 | CallStackService | `src\Editing\DebugEnhanced.cs:302` | 低 |
| `NextFrame` | 方法 | CallStackService | `src\Editing\DebugEnhanced.cs:319` | 低 |
| `PreviousFrame` | 方法 | CallStackService | `src\Editing\DebugEnhanced.cs:320` | 低 |
| `FormatLogMessage` | 方法 | ConditionalBreakpointEvaluator | `src\Editing\DebugEnhanced.cs:420` | 低 |
| `Configurations` | 属性 | DebugCompound | `src\Editing\DebugModelService.cs:46` | 低 |
| `GetConfigurations` | 方法 | DebugConfigurationManager | `src\Editing\DebugModelService.cs:58` | 低 |
| `AddConfiguration` | 方法 | DebugConfigurationManager | `src\Editing\DebugModelService.cs:60` | 低 |
| `RemoveConfiguration` | 方法 | DebugConfigurationManager | `src\Editing\DebugModelService.cs:61` | 低 |
| `SelectConfiguration` | 方法 | DebugConfigurationManager | `src\Editing\DebugModelService.cs:62` | 低 |
| `LoadFromLaunchJson` | 方法 | DebugConfigurationManager | `src\Editing\DebugModelService.cs:64` | 低 |
| `SaveToLaunchJson` | 方法 | DebugConfigurationManager | `src\Editing\DebugModelService.cs:78` | 低 |
| `ProgramPath` | 属性 | DebuggerDescriptor | `src\Editing\DebugModelService.cs:114` | 低 |
| `ShouldPause` | 属性 | ExceptionInfo | `src\Editing\DebugModelService.cs:155` | 低 |
| `StripAnsi` | 方法 | DebugAnsiHandler | `src\Editing\DebugModelService.cs:407` | 低 |
| `ShowProgress` | 方法 | DebugProgressService | `src\Editing\DebugModelService.cs:458` | 低 |
| `HideProgress` | 方法 | DebugProgressService | `src\Editing\DebugModelService.cs:468` | 低 |
| `SetInstructions` | 方法 | DisassemblyView | `src\Editing\DebugModelService.cs:551` | 低 |
| `StartAddress` | 属性 | MemoryRegion | `src\Editing\DebugModelService.cs:559` | 低 |
| `EndAddress` | 属性 | MemoryRegion | `src\Editing\DebugModelService.cs:559` | 低 |
| `Writable` | 属性 | MemoryRegion | `src\Editing\DebugModelService.cs:559` | 低 |
| `GetRegions` | 方法 | DebugMemoryService | `src\Editing\DebugModelService.cs:569` | 低 |
| `ReadMemory` | 方法 | DebugMemoryService | `src\Editing\DebugModelService.cs:570` | 低 |
| `FormatHex` | 方法 | DebugMemoryService | `src\Editing\DebugModelService.cs:571` | 低 |
| `OnWillStart` | 方法 | DebugLifecycleService | `src\Editing\DebugModelService.cs:639` | 低 |
| `OnDidStart` | 方法 | DebugLifecycleService | `src\Editing\DebugModelService.cs:640` | 低 |
| `OnWillStop` | 方法 | DebugLifecycleService | `src\Editing\DebugModelService.cs:641` | 低 |
| `OnDidStop` | 方法 | DebugLifecycleService | `src\Editing\DebugModelService.cs:642` | 低 |
| `FireWillStart` | 方法 | DebugLifecycleService | `src\Editing\DebugModelService.cs:644` | 低 |
| `FireDidStart` | 方法 | DebugLifecycleService | `src\Editing\DebugModelService.cs:645` | 低 |
| `FireWillStop` | 方法 | DebugLifecycleService | `src\Editing\DebugModelService.cs:646` | 低 |
| `FireDidStop` | 方法 | DebugLifecycleService | `src\Editing\DebugModelService.cs:647` | 低 |
| `PresentationHint` | 属性 | DebugSource | `src\Editing\DebugModelService.cs:662` | 低 |
| `GetUri` | 方法 | DebugSource | `src\Editing\DebugModelService.cs:669` | 低 |
| `SaveBreakpoints` | 方法 | DebugStorage | `src\Editing\DebugModelService.cs:684` | 低 |
| `LoadBreakpoints` | 方法 | DebugStorage | `src\Editing\DebugModelService.cs:689` | 低 |
| `SaveWatchExpressions` | 方法 | DebugStorage | `src\Editing\DebugModelService.cs:696` | 低 |
| `LoadWatchExpressions` | 方法 | DebugStorage | `src\Editing\DebugModelService.cs:701` | 低 |
| `GetThreads` | 方法 | DebugModel | `src\Editing\DebugModelService.cs:738` | 低 |
| `AddThread` | 方法 | DebugModel | `src\Editing\DebugModelService.cs:739` | 低 |
| `ClearThreads` | 方法 | DebugModel | `src\Editing\DebugModelService.cs:740` | 低 |
| `FocusSession` | 方法 | DebugViewModel | `src\Editing\DebugModelService.cs:761` | 低 |
| `FocusThread` | 方法 | DebugViewModel | `src\Editing\DebugModelService.cs:762` | 低 |
| `FocusFrame` | 方法 | DebugViewModel | `src\Editing\DebugModelService.cs:763` | 低 |
| `DebugType` | 属性 | DebugContext | `src\Editing\DebugModelService.cs:777` | 低 |
| `ProvideContent` | 方法 | DebugContentProvider | `src\Editing\DebugModelService.cs:808` | 低 |
| `RunDebugWithTask` | 方法 | DebugTaskRunner | `src\Editing\DebugModelService.cs:835` | 低 |
| `GetStackTrace` | 方法 | DAPClient | `src\Editing\DebugService.cs:69` | 低 |
| `ShowActions` | 方法 | CodeActionService | `src\Editing\DebugService.cs:215` | 低 |
| `ConvertTabToSpaces` | 方法 | IndentationController | `src\Editing\DebugService.cs:254` | 低 |
| `ConvertSpacesToTabs` | 方法 | IndentationController | `src\Editing\DebugService.cs:255` | 低 |
| `AddDiff` | 方法 | MultiDiffEditorPanel | `src\Editing\DebugService.cs:273` | 低 |
| `GetMarks` | 方法 | PerformanceMonitor | `src\Editing\DebugService.cs:340` | 低 |
| `GetReport` | 方法 | PerformanceMonitor | `src\Editing\DebugService.cs:345` | 低 |
| `GetProfiles` | 方法 | UserDataProfileService | `src\Editing\DebugService.cs:410` | 低 |
| `CreateProfile` | 方法 | UserDataProfileService | `src\Editing\DebugService.cs:411` | 低 |
| `SwitchProfile` | 方法 | UserDataProfileService | `src\Editing\DebugService.cs:412` | 低 |
| `RemoveProfile` | 方法 | UserDataProfileService | `src\Editing\DebugService.cs:413` | 低 |
| `GetState` | 方法 | EditSessionsService | `src\Editing\DebugService.cs:428` | 低 |
| `ClearState` | 方法 | EditSessionsService | `src\Editing\DebugService.cs:429` | 低 |
| `ExportSession` | 方法 | EditSessionsService | `src\Editing\DebugService.cs:432` | 低 |
| `ImportSession` | 方法 | EditSessionsService | `src\Editing\DebugService.cs:433` | 低 |
| `ExportToFile` | 方法 | ShareService | `src\Editing\DebugService.cs:448` | 低 |
| `WrapInMarkdownCodeBlock` | 方法 | ShareService | `src\Editing\DebugService.cs:450` | 低 |
| `SetPolicy` | 方法 | PolicyService | `src\Editing\DebugService.cs:464` | 低 |
| `GetPolicy` | 方法 | PolicyService | `src\Editing\DebugService.cs:465` | 低 |
| `GetAllPolicies` | 方法 | PolicyService | `src\Editing\DebugService.cs:466` | 低 |
| `ApplyToPreferences` | 方法 | PolicyService | `src\Editing\DebugService.cs:467` | 低 |
| `Relaunch` | 方法 | RelauncherService | `src\Editing\DebugService.cs:480` | 低 |
| `RelaunchWithElevation` | 方法 | RelauncherService | `src\Editing\DebugService.cs:491` | 低 |
| `CheckFileSize` | 方法 | LimitIndicatorService | `src\Editing\DebugService.cs:511` | 低 |
| `CheckOpenEditors` | 方法 | LimitIndicatorService | `src\Editing\DebugService.cs:512` | 低 |
| `CheckSearchResults` | 方法 | LimitIndicatorService | `src\Editing\DebugService.cs:513` | 低 |
| `GetLogs` | 方法 | LogsService | `src\Editing\DebugService.cs:549` | 低 |
| `GetLogsDir` | 方法 | LogsService | `src\Editing\DebugService.cs:551` | 低 |
| `ShouldShowSurvey` | 方法 | SurveyService | `src\Editing\DebugService.cs:586` | 低 |
| `ShowSurvey` | 方法 | SurveyService | `src\Editing\DebugService.cs:589` | 低 |
| `CheckForUpdatesAsync` | 方法 | UpdateService | `src\Editing\DebugService.cs:611` | 低 |
| `DownloadAndInstall` | 方法 | UpdateService | `src\Editing\DebugService.cs:626` | 低 |
| `TrackException` | 方法 | TelemetryService | `src\Editing\DebugService.cs:657` | 低 |
| `GetEvents` | 方法 | TelemetryService | `src\Editing\DebugService.cs:659` | 低 |
| `GetEventCounts` | 方法 | TelemetryService | `src\Editing\DebugService.cs:661` | 低 |
| `GetThemes` | 方法 | ThemeService | `src\Editing\DebugService.cs:791` | 低 |
| `SetTheme` | 方法 | ThemeService | `src\Editing\DebugService.cs:792` | 低 |
| `ShowGrid` | 属性 | SmartAlignmentService | `src\Editing\DesignerContrib.cs:31` | 低 |
| `CalculateSnapLines` | 方法 | SmartAlignmentService | `src\Editing\DesignerContrib.cs:37` | 低 |
| `SnapToGrid` | 方法 | SmartAlignmentService | `src\Editing\DesignerContrib.cs:56` | 低 |
| `InsertIndex` | 属性 | DesignerDragDropState | `src\Editing\DesignerContrib.cs:64` | 低 |
| `CopyOnDrop` | 属性 | DesignerDragDropState | `src\Editing\DesignerContrib.cs:64` | 低 |
| `StartDrag` | 方法 | DesignerDragDropEnhancer | `src\Editing\DesignerContrib.cs:76` | 低 |
| `UpdateDrag` | 方法 | DesignerDragDropEnhancer | `src\Editing\DesignerContrib.cs:77` | 低 |
| `EndDrag` | 方法 | DesignerDragDropEnhancer | `src\Editing\DesignerContrib.cs:78` | 低 |
| `CancelDrag` | 方法 | DesignerDragDropEnhancer | `src\Editing\DesignerContrib.cs:79` | 低 |
| `Migrate` | 方法 | DclToWpfMigrator | `src\Editing\DesignerContrib.cs:294` | 低 |
| `ConvertOdclToWpfEvent` | 方法 | OdclCompatibilityLayer | `src\Editing\DesignerContrib.cs:374` | 高 |
| `ConvertOdclProperty` | 方法 | OdclCompatibilityLayer | `src\Editing\DesignerContrib.cs:375` | 高 |
| `GetAvailableThemes` | 方法 | DesignerThemeManager | `src\Editing\DesignerContrib.cs:401` | 低 |
| `SetTheme` | 方法 | DesignerThemeManager | `src\Editing\DesignerContrib.cs:402` | 低 |
| `GenerateThemeXaml` | 方法 | DesignerThemeManager | `src\Editing\DesignerContrib.cs:403` | 低 |
| `GetCategories` | 方法 | ExtendedControlLibrary | `src\Editing\DesignerContrib.cs:460` | 低 |
| `GetControl` | 方法 | ExtendedControlLibrary | `src\Editing\DesignerContrib.cs:461` | 低 |
| `RemoveControl` | 方法 | ExtendedControlLibrary | `src\Editing\DesignerContrib.cs:463` | 低 |
| `GenerateControlXaml` | 方法 | ExtendedControlLibrary | `src\Editing\DesignerContrib.cs:464` | 低 |
| `GenerateControlDcl` | 方法 | ExtendedControlLibrary | `src\Editing\DesignerContrib.cs:478` | 高 |
| `GetUndoHistory` | 方法 | DesignerUndoRedoManager | `src\Editing\DesignerContrib.cs:522` | 低 |
| `GetRedoHistory` | 方法 | DesignerUndoRedoManager | `src\Editing\DesignerContrib.cs:523` | 低 |
| `GenerateLayoutXaml` | 方法 | SmartLayoutEngine | `src\Editing\DesignerContrib.cs:551` | 低 |
| `SuggestGridColumns` | 方法 | SmartLayoutEngine | `src\Editing\DesignerContrib.cs:601` | 低 |
| `AutoArrange` | 方法 | SmartLayoutEngine | `src\Editing\DesignerContrib.cs:607` | 低 |
| `PropertyOverrides` | 属性 | ResponsiveLayoutRule | `src\Editing\DesignerTools.cs:36` | 低 |
| `GenerateResponsiveXaml` | 方法 | ResponsiveLayoutEngine | `src\Editing\DesignerTools.cs:61` | 低 |
| `GetRules` | 方法 | ResponsiveLayoutEngine | `src\Editing\DesignerTools.cs:94` | 低 |
| `GenerateAlignmentTips` | 方法 | AiLayoutAdvisor | `src\Editing\DesignerTools.cs:193` | 低 |
| `DebounceInterval` | 属性 | XamlHotReloadEngine | `src\Editing\DesignerTools.cs:426` | 低 |
| `StartWatching` | 方法 | XamlHotReloadEngine | `src\Editing\DesignerTools.cs:429` | 低 |
| `StopWatching` | 方法 | XamlHotReloadEngine | `src\Editing\DesignerTools.cs:437` | 低 |
| `ReloadFromText` | 方法 | XamlHotReloadEngine | `src\Editing\DesignerTools.cs:455` | 低 |
| `ValidateXaml` | 方法 | XamlHotReloadEngine | `src\Editing\DesignerTools.cs:466` | 低 |
| `PreviewIcon` | 属性 | ControlTemplateInfo | `src\Editing\DesignerTools.cs:491` | 低 |
| `GetTemplates` | 方法 | DesignerTemplateLibrary | `src\Editing\DesignerTools.cs:532` | 低 |
| `GetCategories` | 方法 | DesignerTemplateLibrary | `src\Editing\DesignerTools.cs:534` | 低 |
| `GetTemplate` | 方法 | DesignerTemplateLibrary | `src\Editing\DesignerTools.cs:535` | 低 |
| `AddTemplate` | 方法 | DesignerTemplateLibrary | `src\Editing\DesignerTools.cs:536` | 低 |
| `RemoveTemplate` | 方法 | DesignerTemplateLibrary | `src\Editing\DesignerTools.cs:537` | 低 |
| `ApplyUniformSpacing` | 方法 | SpacingDistributionAnalyzer | `src\Editing\DesignerTools.cs:611` | 低 |
| `GetCategories` | 方法 | DesignerKeyboardShortcuts | `src\Editing\DesignerTools.cs:688` | 低 |
| `GetShortcut` | 方法 | DesignerKeyboardShortcuts | `src\Editing\DesignerTools.cs:689` | 低 |
| `RegisterShortcut` | 方法 | DesignerKeyboardShortcuts | `src\Editing\DesignerTools.cs:690` | 低 |
| `RemoveShortcut` | 方法 | DesignerKeyboardShortcuts | `src\Editing\DesignerTools.cs:691` | 低 |
| `RemoveControl` | 方法 | ZOrderManager | `src\Editing\DesignerTools.cs:707` | 低 |
| `BringForward` | 方法 | ZOrderManager | `src\Editing\DesignerTools.cs:710` | 低 |
| `SendBackward` | 方法 | ZOrderManager | `src\Editing\DesignerTools.cs:711` | 低 |
| `GetZOrder` | 方法 | ZOrderManager | `src\Editing\DesignerTools.cs:713` | 低 |
| `SetZOrder` | 方法 | ZOrderManager | `src\Editing\DesignerTools.cs:714` | 低 |
| `GetAllGroups` | 方法 | GroupManager | `src\Editing\DesignerTools.cs:757` | 低 |
| `RenameGroup` | 方法 | GroupManager | `src\Editing\DesignerTools.cs:759` | 低 |
| `IsGrouped` | 方法 | GroupManager | `src\Editing\DesignerTools.cs:760` | 低 |
| `GetGroupMembers` | 方法 | GroupManager | `src\Editing\DesignerTools.cs:761` | 低 |
| `AddToGroup` | 方法 | GroupManager | `src\Editing\DesignerTools.cs:762` | 低 |
| `RemoveFromGroup` | 方法 | GroupManager | `src\Editing\DesignerTools.cs:763` | 低 |
| `UpdateControls` | 方法 | MinimapNavigator | `src\Editing\DesignerTools.cs:841` | 低 |
| `SetViewport` | 方法 | MinimapNavigator | `src\Editing\DesignerTools.cs:848` | 低 |
| `ToggleSelect` | 方法 | MultiSelectionManager | `src\Editing\DesignerTools.cs:880` | 低 |
| `SelectInRect` | 方法 | MultiSelectionManager | `src\Editing\DesignerTools.cs:887` | 低 |
| `GetPrimary` | 方法 | MultiSelectionManager | `src\Editing\DesignerTools.cs:902` | 低 |
| `IsMultiSelect` | 属性 | MultiSelectionManager | `src\Editing\DesignerTools.cs:905` | 低 |
| `LockAll` | 方法 | LockHideManager | `src\Editing\DesignerTools.cs:928` | 低 |
| `UnlockAll` | 方法 | LockHideManager | `src\Editing\DesignerTools.cs:929` | 低 |
| `HideAll` | 方法 | LockHideManager | `src\Editing\DesignerTools.cs:930` | 低 |
| `GetAllStates` | 方法 | LockHideManager | `src\Editing\DesignerTools.cs:932` | 低 |
| `BuildContextMenu` | 方法 | DesignerContextMenuBuilder | `src\Editing\DesignerTools.cs:946` | 低 |
| `ExecuteStep` | 方法 | MigrationWizard | `src\Editing\DesignerTools.cs:1042` | 低 |
| `IsFinished` | 属性 | MigrationWizard | `src\Editing\DesignerTools.cs:1081` | 低 |
| `AddAnnotation` | 方法 | DesignerAnnotationSystem | `src\Editing\DesignerTools.cs:1170` | 低 |
| `RemoveAnnotation` | 方法 | DesignerAnnotationSystem | `src\Editing\DesignerTools.cs:1178` | 低 |
| `GetForControl` | 方法 | DesignerAnnotationSystem | `src\Editing\DesignerTools.cs:1180` | 低 |
| `UpdateAnnotation` | 方法 | DesignerAnnotationSystem | `src\Editing\DesignerTools.cs:1181` | 低 |
| `ExportAnnotations` | 方法 | DesignerAnnotationSystem | `src\Editing\DesignerTools.cs:1183` | 低 |
| `AddResource` | 方法 | DesignerStyleResourceManager | `src\Editing\DesignerTools.cs:1230` | 低 |
| `RemoveResource` | 方法 | DesignerStyleResourceManager | `src\Editing\DesignerTools.cs:1231` | 低 |
| `GenerateResourceDictionaryXaml` | 方法 | DesignerStyleResourceManager | `src\Editing\DesignerTools.cs:1232` | 低 |
| `SaveSnapshot` | 方法 | DesignerVersionHistory | `src\Editing\DesignerTools.cs:1272` | 低 |
| `DeleteSnapshot` | 方法 | DesignerVersionHistory | `src\Editing\DesignerTools.cs:1282` | 低 |
| `DiffSnapshots` | 方法 | DesignerVersionHistory | `src\Editing\DesignerTools.cs:1284` | 低 |
| `GetByFormat` | 方法 | DesignerSnippetManager | `src\Editing\DesignerTools.cs:1360` | 低 |
| `AddSnippet` | 方法 | DesignerSnippetManager | `src\Editing\DesignerTools.cs:1362` | 低 |
| `RemoveSnippet` | 方法 | DesignerSnippetManager | `src\Editing\DesignerTools.cs:1363` | 低 |
| `ExpandSnippet` | 方法 | DesignerSnippetManager | `src\Editing\DesignerTools.cs:1364` | 低 |
| `ValidateXaml` | 方法 | DesignerValidator | `src\Editing\DesignerTools.cs:1425` | 低 |
| `GetIcon` | 方法 | SymbolKindNames | `src\Editing\DocumentSymbols.cs:53` | 低 |
| `Trail` | 属性 | BreadcrumbData | `src\Editing\DocumentSymbols.cs:376` | 低 |
| `GetBreadcrumb` | 方法 | DocumentSymbolBreadcrumbProvider | `src\Editing\DocumentSymbols.cs:391` | 低 |
| `CloseFile` | 方法 | EditorTabBarService | `src\Editing\DragDropFileService.cs:107` | 低 |
| `MoveTab` | 方法 | EditorTabBarService | `src\Editing\DragDropFileService.cs:114` | 低 |
| `SetModified` | 方法 | EditorTabBarService | `src\Editing\DragDropFileService.cs:128` | 低 |
| `HandleDragOver` | 方法 | DragDropFileService | `src\Editing\DragDropFileService.cs:164` | 低 |
| `FilterOpenableFiles` | 方法 | DragDropFileService | `src\Editing\DragDropFileService.cs:178` | 低 |
| `AddColumnUp` | 方法 | ColumnSelectionController | `src\Editing\EditorCommands.cs:219` | 低 |
| `AddColumnDown` | 方法 | ColumnSelectionController | `src\Editing\EditorCommands.cs:220` | 低 |
| `Draw` | 方法 | IndentGuidesRenderer | `src\Editing\EditorCommands.cs:230` | 低 |
| `Draw` | 方法 | CodeLensRenderer | `src\Editing\EditorCommands.cs:285` | 低 |
| `UpdateMarkers` | 方法 | ErrorNavigator | `src\Editing\EditorCommands.cs:305` | 低 |
| `Draw` | 方法 | InlayHintsRenderer | `src\Editing\EditorCommands.cs:404` | 低 |
| `Draw` | 方法 | UnicodeHighlighter | `src\Editing\EditorCommands.cs:598` | 低 |
| `Draw` | 方法 | BracketMatchHighlighter | `src\Editing\EditorContribActions.cs:46` | 低 |
| `SelectToBracket` | 方法 | SelectToBracketController | `src\Editing\EditorContribActions.cs:150` | 低 |
| `Draw` | 方法 | SectionHeaderRenderer | `src\Editing\EditorContribActions.cs:248` | 低 |
| `Draw` | 方法 | PlaceholderTextRenderer | `src\Editing\EditorContribActions.cs:370` | 低 |
| `SmartPaste` | 方法 | SmartPasteController | `src\Editing\EditorContribActions.cs:495` | 低 |
| `RestoreState` | 方法 | EditorStateManager | `src\Editing\EditorContribActions.cs:538` | 低 |
| `ClearState` | 方法 | EditorStateManager | `src\Editing\EditorContribActions.cs:550` | 低 |
| `GetInfo` | 方法 | GpuAccelerationInfo | `src\Editing\EditorContribActions.cs:574` | 低 |
| `OldContent` | 属性 | DiffEntry | `src\Editing\EditorContribCore.cs:785` | 低 |
| `NewContent` | 属性 | DiffEntry | `src\Editing\EditorContribCore.cs:786` | 低 |
| `DefaultText` | 属性 | TabStop | `src\Editing\EditorContribExtras.cs:49` | 低 |
| `AddCursorAbove` | 方法 | MultiCursorController | `src\Editing\EditorContribExtras.cs:394` | 低 |
| `AddCursorBelow` | 方法 | MultiCursorController | `src\Editing\EditorContribExtras.cs:408` | 低 |
| `Draw` | 方法 | WordHighlighter | `src\Editing\EditorContribExtras.cs:673` | 低 |
| `Draw` | 方法 | BracketGuidesRenderer | `src\Editing\EditorContribExtras.cs:724` | 低 |
| `SetSearch` | 方法 | FindMatchHighlighter | `src\Editing\EditorContribExtras.cs:888` | 低 |
| `Draw` | 方法 | FindMatchHighlighter | `src\Editing\EditorContribExtras.cs:937` | 低 |
| `ReplaceWithGroups` | 方法 | FindMatchHighlighter | `src\Editing\EditorContribExtras.cs:975` | 低 |
| `Draw` | 方法 | CaretLineRenderer | `src\Editing\EditorDecorations.cs:56` | 低 |
| `Draw` | 方法 | WordHighlightRenderer | `src\Editing\EditorDecorations.cs:168` | 低 |
| `Draw` | 方法 | DiagnosticBackgroundRenderer | `src\Editing\EditorDecorations.cs:283` | 低 |
| `ComputeFoldings` | 方法 | FoldingStrategyService | `src\Editing\EditorEnhanced.cs:43` | 低 |
| `ComputeGuides` | 方法 | IndentGuideService | `src\Editing\EditorEnhanced.cs:206` | 低 |
| `HasMultipleCursors` | 属性 | MultiCursorEnhancedService | `src\Editing\EditorEnhanced.cs:267` | 低 |
| `SetSingleCursor` | 方法 | MultiCursorEnhancedService | `src\Editing\EditorEnhanced.cs:270` | 低 |
| `AddCursorAbove` | 方法 | MultiCursorEnhancedService | `src\Editing\EditorEnhanced.cs:312` | 低 |
| `AddCursorBelow` | 方法 | MultiCursorEnhancedService | `src\Editing\EditorEnhanced.cs:313` | 低 |
| `ExpandSelection` | 方法 | SmartSelectService | `src\Editing\EditorEnhanced.cs:346` | 低 |
| `ShrinkSelection` | 方法 | SmartSelectService | `src\Editing\EditorEnhanced.cs:372` | 低 |
| `ExpandSnippet` | 方法 | SnippetCompletionEnhancedService | `src\Editing\EditorEnhancedExtras.cs:106` | 低 |
| `HandleColumnSelect` | 方法 | ColumnSelectionEnhancedService | `src\Editing\EditorEnhancedExtras.cs:210` | 低 |
| `ScrollPageDown` | 方法 | SmoothScrollEnhancedService | `src\Editing\EditorEnhancedExtras.cs:302` | 低 |
| `ScrollPageUp` | 方法 | SmoothScrollEnhancedService | `src\Editing\EditorEnhancedExtras.cs:310` | 低 |
| `GetSummary` | 方法 | DiffComputer | `src\Editing\EditorFeaturesExtended.cs:186` | 低 |
| `Draw` | 方法 | StickyScrollRenderer | `src\Editing\EditorFeaturesExtended.cs:640` | 低 |
| `HasProgress` | 属性 | ToastNotification | `src\Editing\EditorFeaturesExtended.cs:769` | 低 |
| `ShowWithActions` | 方法 | NotificationCenter | `src\Editing\EditorFeaturesExtended.cs:797` | 低 |
| `Encrypt` | 方法 | EncryptionService | `src\Editing\EditorFeaturesExtended.cs:1144` | 低 |
| `Decrypt` | 方法 | EncryptionService | `src\Editing\EditorFeaturesExtended.cs:1158` | 低 |
| `CursorLine` | 属性 | EditSessionFile | `src\Editing\EditorFeaturesExtended.cs:1190` | 低 |
| `CursorColumn` | 属性 | EditSessionFile | `src\Editing\EditorFeaturesExtended.cs:1191` | 低 |
| `FormatOnSave` | 属性 | FormatService | `src\Editing\EditorFeaturesLanguage.cs:152` | 低 |
| `FormatOnPaste` | 属性 | FormatService | `src\Editing\EditorFeaturesLanguage.cs:153` | 低 |
| `FormatOnTypeTrigger` | 方法 | FormatService | `src\Editing\EditorFeaturesLanguage.cs:189` | 低 |
| `GetRepositories` | 方法 | SCMService | `src\Editing\EditorFeaturesLanguage.cs:390` | 低 |
| `RegisterTask` | 方法 | TaskService | `src\Editing\EditorFeaturesLanguage.cs:478` | 低 |
| `GetTasks` | 方法 | TaskService | `src\Editing\EditorFeaturesLanguage.cs:479` | 低 |
| `GetTasksByGroup` | 方法 | TaskService | `src\Editing\EditorFeaturesLanguage.cs:481` | 低 |
| `StopAll` | 方法 | TaskService | `src\Editing\EditorFeaturesLanguage.cs:512` | 低 |
| `LoadFromJson` | 方法 | TaskService | `src\Editing\EditorFeaturesLanguage.cs:514` | 低 |
| `RenderHints` | 方法 | InlayHintsController | `src\Editing\EditorFeaturesLanguage.cs:694` | 低 |
| `Draw` | 方法 | DocumentHighlightRenderer | `src\Editing\EditorFeaturesLanguage.cs:1017` | 低 |
| `EnsureFinalNewline` | 方法 | InsertFinalNewlineService | `src\Editing\EditorFeaturesLanguage.cs:1132` | 低 |
| `TruncateForRendering` | 方法 | LongLinesHelper | `src\Editing\EditorFeaturesLanguage.cs:1163` | 低 |
| `IsLongLine` | 方法 | LongLinesHelper | `src\Editing\EditorFeaturesLanguage.cs:1164` | 低 |
| `Draw` | 方法 | UnicodeHighlightRenderer | `src\Editing\EditorFeaturesLanguage.cs:1269` | 低 |
| `Draw` | 方法 | MarkerGutterRenderer | `src\Editing\EditorFeaturesMain.cs:848` | 低 |
| `GetMatchingSnippets` | 方法 | SnippetCompletionProvider | `src\Editing\EditorFeaturesMain.cs:901` | 低 |
| `ToggleFoldAtCaret` | 方法 | FoldingManagerEnhanced | `src\Editing\EditorFeaturesMain.cs:1051` | 低 |
| `UpdateMarkers` | 方法 | OverviewRuler | `src\Editing\EditorFeaturesMain.cs:1162` | 低 |
| `PlayError` | 方法 | AccessibilitySignalService | `src\Editing\EditorFeaturesMain.cs:1267` | 低 |
| `PlayWarning` | 方法 | AccessibilitySignalService | `src\Editing\EditorFeaturesMain.cs:1268` | 低 |
| `PlayInfo` | 方法 | AccessibilitySignalService | `src\Editing\EditorFeaturesMain.cs:1269` | 低 |
| `PlaySave` | 方法 | AccessibilitySignalService | `src\Editing\EditorFeaturesMain.cs:1270` | 低 |
| `PlayFold` | 方法 | AccessibilitySignalService | `src\Editing\EditorFeaturesMain.cs:1271` | 低 |
| `PlayBreakpointHit` | 方法 | AccessibilitySignalService | `src\Editing\EditorFeaturesMain.cs:1272` | 低 |
| `CheckFile` | 方法 | LimitIndicator | `src\Editing\EditorFeaturesMain.cs:1313` | 低 |
| `TruncateOutput` | 方法 | LimitIndicator | `src\Editing\EditorFeaturesMain.cs:1328` | 低 |
| `ShowSyncSettings` | 方法 | UserDataSyncService | `src\Editing\EditorFeaturesMain.cs:1488` | 低 |
| `Untrust` | 方法 | WorkspaceTrustService | `src\Editing\EditorFeaturesMain.cs:1530` | 低 |
| `RequestTrust` | 方法 | WorkspaceTrustService | `src\Editing\EditorFeaturesMain.cs:1533` | 低 |
| `SetRemote` | 方法 | RemoteIndicator | `src\Editing\EditorFeaturesMain.cs:1560` | 低 |
| `TryExpand` | 方法 | EmmetExpander | `src\Editing\EditorFeaturesMain.cs:1782` | 低 |
| `MediaPath` | 属性 | WalkthroughStep | `src\Editing\EditorFeaturesMisc.cs:33` | 低 |
| `GetSteps` | 方法 | WalkthroughService | `src\Editing\EditorFeaturesMisc.cs:69` | 低 |
| `GetCategories` | 方法 | WalkthroughService | `src\Editing\EditorFeaturesMisc.cs:71` | 低 |
| `MarkCompleted` | 方法 | WalkthroughService | `src\Editing\EditorFeaturesMisc.cs:72` | 低 |
| `FindLinkedRanges` | 方法 | LinkedEditingProvider | `src\Editing\EditorFeaturesMisc.cs:388` | 低 |
| `RegisterDynamicTooltip` | 方法 | StatusBarTooltipService | `src\Editing\EditorFeaturesMisc.cs:532` | 低 |
| `GetTooltip` | 方法 | StatusBarTooltipService | `src\Editing\EditorFeaturesMisc.cs:537` | 低 |
| `UpdateLanguageStatus` | 方法 | StatusBarTooltipService | `src\Editing\EditorFeaturesMisc.cs:544` | 低 |
| `UpdatePositionStatus` | 方法 | StatusBarTooltipService | `src\Editing\EditorFeaturesMisc.cs:551` | 低 |
| `UpdateIndentStatus` | 方法 | StatusBarTooltipService | `src\Editing\EditorFeaturesMisc.cs:559` | 低 |
| `StartProgress` | 方法 | ProgressIndicator | `src\Editing\EditorFeaturesMisc.cs:578` | 低 |
| `CompleteProgress` | 方法 | ProgressIndicator | `src\Editing\EditorFeaturesMisc.cs:594` | 低 |
| `CancelProgress` | 方法 | ProgressIndicator | `src\Editing\EditorFeaturesMisc.cs:604` | 低 |
| `GetActiveProgressIds` | 方法 | ProgressIndicator | `src\Editing\EditorFeaturesMisc.cs:613` | 低 |
| `ForwardPort` | 方法 | PortForwardingService | `src\Editing\EditorFeaturesMisc.cs:642` | 低 |
| `ClosePort` | 方法 | PortForwardingService | `src\Editing\EditorFeaturesMisc.cs:661` | 低 |
| `GetForwardedPorts` | 方法 | PortForwardingService | `src\Editing\EditorFeaturesMisc.cs:670` | 低 |
| `GetListeningPorts` | 方法 | PortForwardingService | `src\Editing\EditorFeaturesMisc.cs:672` | 低 |
| `StartSession` | 方法 | SessionShareService | `src\Editing\EditorFeaturesMisc.cs:730` | 低 |
| `JoinSession` | 方法 | SessionShareService | `src\Editing\EditorFeaturesMisc.cs:745` | 低 |
| `LeaveSession` | 方法 | SessionShareService | `src\Editing\EditorFeaturesMisc.cs:759` | 低 |
| `AddParticipant` | 方法 | SessionShareService | `src\Editing\EditorFeaturesMisc.cs:765` | 低 |
| `RemoveParticipant` | 方法 | SessionShareService | `src\Editing\EditorFeaturesMisc.cs:772` | 低 |
| `ResetZoom` | 方法 | EditorZoomService | `src\Editing\EditorFeaturesMisc.cs:796` | 低 |
| `ApplyZoom` | 方法 | EditorZoomService | `src\Editing\EditorFeaturesMisc.cs:797` | 低 |
| `GetStickyLines` | 方法 | StickyScrollProvider | `src\Editing\EditorFeaturesMisc.cs:819` | 低 |
| `FindPairs` | 方法 | BracketPairColorizer | `src\Editing\EditorFeaturesMisc.cs:884` | 低 |
| `RemoveItem` | 方法 | ContextMenuService | `src\Editing\EditorFeaturesMisc.cs:991` | 低 |
| `BuildContextMenu` | 方法 | ContextMenuService | `src\Editing\EditorFeaturesMisc.cs:993` | 低 |
| `ActiveTab` | 属性 | TabManagementService | `src\Editing\EditorFeaturesMisc.cs:1043` | 低 |
| `TabCount` | 属性 | TabManagementService | `src\Editing\EditorFeaturesMisc.cs:1044` | 低 |
| `OpenTab` | 方法 | TabManagementService | `src\Editing\EditorFeaturesMisc.cs:1046` | 低 |
| `CloseOthers` | 方法 | TabManagementService | `src\Editing\EditorFeaturesMisc.cs:1097` | 低 |
| `CloseSaved` | 方法 | TabManagementService | `src\Editing\EditorFeaturesMisc.cs:1111` | 低 |
| `PinTab` | 方法 | TabManagementService | `src\Editing\EditorFeaturesMisc.cs:1117` | 低 |
| `MarkDirty` | 方法 | TabManagementService | `src\Editing\EditorFeaturesMisc.cs:1125` | 低 |
| `PromotePreview` | 方法 | TabManagementService | `src\Editing\EditorFeaturesMisc.cs:1132` | 低 |
| `SetActive` | 方法 | TabManagementService | `src\Editing\EditorFeaturesMisc.cs:1138` | 低 |
| `MoveTab` | 方法 | TabManagementService | `src\Editing\EditorFeaturesMisc.cs:1148` | 低 |
| `Draw` | 方法 | GhostTextController | `src\Editing\EditorLanguageFeatures.cs:450` | 低 |
| `ApplyToEditor` | 方法 | EditorOptionsManager | `src\Editing\EditorPlatform.cs:36` | 低 |
| `SetOption` | 方法 | EditorOptionsManager | `src\Editing\EditorPlatform.cs:47` | 低 |
| `ConfigurationFile` | 属性 | LanguageDescriptor | `src\Editing\EditorPlatform.cs:86` | 低 |
| `FirstLineRegex` | 属性 | LanguageDescriptor | `src\Editing\EditorPlatform.cs:87` | 低 |
| `GetLanguages` | 方法 | LanguageService | `src\Editing\EditorPlatform.cs:136` | 低 |
| `GetLanguage` | 方法 | LanguageService | `src\Editing\EditorPlatform.cs:137` | 低 |
| `StopWatching` | 方法 | FileWatcherService | `src\Editing\EditorPlatform.cs:354` | 低 |
| `Draw` | 方法 | SemanticHighlighter | `src\Editing\EditorPlatform.cs:439` | 低 |
| `Draw` | 方法 | LongLinesWarningRenderer | `src\Editing\EditorPlatform.cs:709` | 低 |
| `AdditionalResources` | 属性 | EditorTabInfo | `src\Editing\EditorWorkbenchServices.cs:42` | 低 |
| `LayoutOrientation` | 属性 | TabGroup | `src\Editing\EditorWorkbenchServices.cs:53` | 低 |
| `GetGroups` | 方法 | EditorTabsManager | `src\Editing\EditorWorkbenchServices.cs:72` | 低 |
| `CloseGroup` | 方法 | EditorTabsManager | `src\Editing\EditorWorkbenchServices.cs:85` | 低 |
| `OpenTab` | 方法 | EditorTabsManager | `src\Editing\EditorWorkbenchServices.cs:93` | 低 |
| `PinTab` | 方法 | EditorTabsManager | `src\Editing\EditorWorkbenchServices.cs:152` | 低 |
| `MarkDirty` | 方法 | EditorTabsManager | `src\Editing\EditorWorkbenchServices.cs:161` | 低 |
| `GetDirtyTabs` | 方法 | EditorTabsManager | `src\Editing\EditorWorkbenchServices.cs:171` | 低 |
| `MoveTab` | 方法 | EditorTabsManager | `src\Editing\EditorWorkbenchServices.cs:173` | 低 |
| `GetPanels` | 方法 | PanelLayoutService | `src\Editing\EditorWorkbenchServices.cs:253` | 低 |
| `GetPanelsByArea` | 方法 | PanelLayoutService | `src\Editing\EditorWorkbenchServices.cs:254` | 低 |
| `TogglePanel` | 方法 | PanelLayoutService | `src\Editing\EditorWorkbenchServices.cs:256` | 低 |
| `ToggleCollapse` | 方法 | PanelLayoutService | `src\Editing\EditorWorkbenchServices.cs:257` | 低 |
| `AutoForwardEnabled` | 属性 | PortAutoForwardingService | `src\Editing\EditorWorkbenchServices.cs:289` | 低 |
| `GetForwardedPorts` | 方法 | PortAutoForwardingService | `src\Editing\EditorWorkbenchServices.cs:295` | 低 |
| `MonitorProcess` | 方法 | PortAutoForwardingService | `src\Editing\EditorWorkbenchServices.cs:327` | 低 |
| `GetUrl` | 方法 | PortAutoForwardingService | `src\Editing\EditorWorkbenchServices.cs:333` | 低 |
| `AutoForwardDetectedPorts` | 方法 | PortAutoForwardingService | `src\Editing\EditorWorkbenchServices.cs:358` | 低 |
| `GetVariableNames` | 方法 | SnippetVariableService | `src\Editing\EditorWorkbenchServices.cs:449` | 低 |
| `GetSuggestions` | 方法 | SnippetSuggestionProvider | `src\Editing\EditorWorkbenchServices.cs:498` | 低 |
| `LoadFromFile` | 方法 | SnippetSuggestionProvider | `src\Editing\EditorWorkbenchServices.cs:512` | 低 |
| `IndexFile` | 方法 | GotoSymbolService | `src\Editing\EditorWorkbenchServices.cs:559` | 低 |
| `GotoSymbol` | 方法 | GotoSymbolService | `src\Editing\EditorWorkbenchServices.cs:609` | 低 |
| `ParseGotoInput` | 方法 | GotoLineService | `src\Editing\EditorWorkbenchServices.cs:635` | 低 |
| `ParseFileGoto` | 方法 | GotoLineService | `src\Editing\EditorWorkbenchServices.cs:648` | 低 |
| `FindInSelection` | 属性 | FindOptions | `src\Editing\EditorWorkbenchServices.cs:729` | 低 |
| `FindInFile` | 方法 | FindWidgetService | `src\Editing\EditorWorkbenchServices.cs:816` | 低 |
| `FindInSelection` | 方法 | FindWidgetService | `src\Editing\EditorWorkbenchServices.cs:825` | 低 |
| `CreateDiff` | 方法 | DiffEditorService | `src\Editing\EditorWorkbenchServices.cs:911` | 低 |
| `GenerateInlineDiff` | 方法 | DiffEditorService | `src\Editing\EditorWorkbenchServices.cs:1009` | 低 |
| `ResolveAll` | 方法 | MergeEditorService | `src\Editing\EditorWorkbenchServices.cs:1098` | 低 |
| `SetDecorations` | 方法 | GutterDecorationService | `src\Editing\EditorWorkbenchServices.cs:1149` | 低 |
| `AddDecoration` | 方法 | GutterDecorationService | `src\Editing\EditorWorkbenchServices.cs:1159` | 低 |
| `ClearFile` | 方法 | GutterDecorationService | `src\Editing\EditorWorkbenchServices.cs:1166` | 低 |
| `GetOverviewRulerEntries` | 方法 | GutterDecorationService | `src\Editing\EditorWorkbenchServices.cs:1171` | 低 |
| `GetEntries` | 方法 | DebugConsoleService | `src\Editing\EditorWorkbenchServices.cs:1230` | 低 |
| `GetHistoryPrevious` | 方法 | DebugConsoleService | `src\Editing\EditorWorkbenchServices.cs:1274` | 低 |
| `GetHistoryNext` | 方法 | DebugConsoleService | `src\Editing\EditorWorkbenchServices.cs:1281` | 低 |
| `GetHover` | 方法 | DebugHoverService | `src\Editing\EditorWorkbenchServices.cs:1345` | 低 |
| `GetStepTargets` | 方法 | StepIntoTargetService | `src\Editing\EditorWorkbenchServices.cs:1409` | 低 |
| `BlameLine` | 方法 | GitBlameService | `src\Editing\EditorWorkbenchServices.cs:1516` | 低 |
| `FormatBlameTooltip` | 方法 | GitBlameService | `src\Editing\EditorWorkbenchServices.cs:1522` | 低 |
| `GetCommitGraph` | 方法 | CommitGraphService | `src\Editing\EditorWorkbenchServices.cs:1561` | 低 |
| `GetRemotes` | 方法 | CloneDialogService | `src\Editing\EditorWorkbenchServices.cs:1670` | 低 |
| `CloneAsync` | 方法 | CloneDialogService | `src\Editing\EditorWorkbenchServices.cs:1704` | 低 |
| `ValidateUrl` | 方法 | CloneDialogService | `src\Editing\EditorWorkbenchServices.cs:1736` | 低 |
| `SuggestFolderName` | 方法 | CloneDialogService | `src\Editing\EditorWorkbenchServices.cs:1742` | 低 |
| `ReadFileAuto` | 方法 | EncodingDetector | `src\Editing\EncodingService.cs:172` | 低 |
| `ScanExtensions` | 方法 | ExtensionHost | `src\Editing\ExtensionsContrib.cs:92` | 低 |
| `GetInstalled` | 方法 | ExtensionService | `src\Editing\ExtensionsContrib.cs:134` | 低 |
| `GetActive` | 方法 | ExtensionService | `src\Editing\ExtensionsContrib.cs:135` | 低 |
| `GetExtensionId` | 方法 | ExtensionService | `src\Editing\ExtensionsContrib.cs:142` | 低 |
| `GetLanguages` | 方法 | LanguageConfigurationService | `src\Editing\ExtensionsContrib.cs:291` | 低 |
| `GetCommentPrefix` | 方法 | LanguageConfigurationService | `src\Editing\ExtensionsContrib.cs:292` | 低 |
| `ShowReferences` | 方法 | ReferencesViewPanel | `src\Editing\ExtensionsContrib.cs:367` | 低 |
| `SearchInDirectory` | 方法 | SearchResultProvider | `src\Editing\ExtensionsContrib.cs:413` | 低 |
| `FormatResults` | 方法 | SearchResultProvider | `src\Editing\ExtensionsContrib.cs:418` | 低 |
| `GetForwardedPorts` | 方法 | TunnelForwardingService | `src\Editing\ExtensionsContrib.cs:501` | 低 |
| `StopAll` | 方法 | TunnelForwardingService | `src\Editing\ExtensionsContrib.cs:502` | 低 |
| `GetSuggestions` | 方法 | TerminalSuggestionService | `src\Editing\ExtensionsContrib.cs:533` | 低 |
| `AddSuggestion` | 方法 | TerminalSuggestionService | `src\Editing\ExtensionsContrib.cs:542` | 低 |
| `AddDependency` | 方法 | ExtensionDependencyResolver | `src\Editing\ExtensionsContrib.cs:606` | 低 |
| `GetMissingDependencies` | 方法 | ExtensionDependencyResolver | `src\Editing\ExtensionsContrib.cs:608` | 低 |
| `ResolveActivationOrder` | 方法 | ExtensionDependencyResolver | `src\Editing\ExtensionsContrib.cs:613` | 低 |
| `TryAutoLaunch` | 方法 | DebugAutoLaunchService | `src\Editing\ExtensionsContrib.cs:635` | 低 |
| `CheckOutput` | 方法 | DebugServerReadyDetector | `src\Editing\ExtensionsContrib.cs:656` | 低 |
| `OpenInBrowser` | 方法 | DebugServerReadyDetector | `src\Editing\ExtensionsContrib.cs:663` | 低 |
| `ValidateManifest` | 方法 | ExtensionScanner | `src\Editing\ExtensionsContrib.cs:740` | 低 |
| `GetSettingCompletions` | 方法 | SettingsDocumentHelper | `src\Editing\ExtensionsContrib.cs:760` | 低 |
| `GetSettingValueCompletions` | 方法 | SettingsDocumentHelper | `src\Editing\ExtensionsContrib.cs:776` | 低 |
| `GetSettingDescription` | 方法 | SettingsDocumentHelper | `src\Editing\ExtensionsContrib.cs:789` | 低 |
| `LoadFromIpynb` | 方法 | NotebookService_Old19 | `src\Editing\ExtensionsContrib.cs:826` | 低 |
| `SaveAsIpynb` | 方法 | NotebookService_Old19 | `src\Editing\ExtensionsContrib.cs:834` | 低 |
| `ExecuteCell` | 方法 | NotebookService_Old19 | `src\Editing\ExtensionsContrib.cs:855` | 低 |
| `GetPacks` | 方法 | LanguagePackService | `src\Editing\ExtensionsContrib.cs:886` | 低 |
| `GetPack` | 方法 | LanguagePackService | `src\Editing\ExtensionsContrib.cs:887` | 低 |
| `ValidatePackageJson` | 方法 | ExtensionEditingHelper | `src\Editing\ExtensionsContrib.cs:900` | 低 |
| `GeneratePackageJsonTemplate` | 方法 | ExtensionEditingHelper | `src\Editing\ExtensionsContrib.cs:912` | 低 |
| `GetThemes` | 方法 | ThemeProvider | `src\Editing\ExtensionsContrib.cs:965` | 低 |
| `GetDarkThemes` | 方法 | ThemeProvider | `src\Editing\ExtensionsContrib.cs:967` | 低 |
| `GetLightThemes` | 方法 | ThemeProvider | `src\Editing\ExtensionsContrib.cs:968` | 低 |
| `RegisterTheme` | 方法 | ThemeProvider | `src\Editing\ExtensionsContrib.cs:969` | 低 |
| `Login` | 方法 | GitHubAuthProvider | `src\Editing\ExtensionsContrib.cs:984` | 低 |
| `Logout` | 方法 | GitHubAuthProvider | `src\Editing\ExtensionsContrib.cs:992` | 低 |
| `Login` | 方法 | MicrosoftAuthProvider | `src\Editing\ExtensionsContrib.cs:1008` | 低 |
| `Logout` | 方法 | MicrosoftAuthProvider | `src\Editing\ExtensionsContrib.cs:1016` | 低 |
| `ParseScripts` | 方法 | NpmService | `src\Editing\ExtensionsContrib.cs:1037` | 低 |
| `RunScript` | 方法 | NpmService | `src\Editing\ExtensionsContrib.cs:1055` | 低 |
| `License` | 属性 | ExtensionManifestEnhanced | `src\Editing\ExtensionSystemEnhanced.cs:39` | 低 |
| `OnFileSystem` | 属性 | ExtensionActivationEvents | `src\Editing\ExtensionSystemEnhanced.cs:48` | 低 |
| `OnWorkspaceContains` | 属性 | ExtensionActivationEvents | `src\Editing\ExtensionSystemEnhanced.cs:49` | 低 |
| `InstallDate` | 属性 | InstalledExtension | `src\Editing\ExtensionSystemEnhanced.cs:105` | 低 |
| `CheckActivation` | 方法 | ExtensionManagerEnhanced | `src\Editing\ExtensionSystemEnhanced.cs:268` | 低 |
| `GetAllExtensions` | 方法 | ExtensionManagerEnhanced | `src\Editing\ExtensionSystemEnhanced.cs:300` | 低 |
| `GetActivatedExtensions` | 方法 | ExtensionManagerEnhanced | `src\Editing\ExtensionSystemEnhanced.cs:303` | 低 |
| `ForExtension` | 方法 | FileTemplates | `src\Editing\FileTemplates.cs:66` | 低 |
| `IsSearching` | 属性 | FindReplaceState | `src\Editing\FindWidget.cs:34` | 低 |
| `CanNavigateBack` | 方法 | FindReplaceState | `src\Editing\FindWidget.cs:61` | 低 |
| `CanNavigateForward` | 方法 | FindReplaceState | `src\Editing\FindWidget.cs:62` | 低 |
| `ToggleReplace` | 方法 | FindWidget | `src\Editing\FindWidget.cs:443` | 低 |
| `Widget` | 属性 | FindReplaceController | `src\Editing\FindWidget.cs:458` | 低 |
| `StartFind` | 方法 | FindReplaceController | `src\Editing\FindWidget.cs:481` | 低 |
| `StartReplace` | 方法 | FindReplaceController | `src\Editing\FindWidget.cs:486` | 低 |
| `CloseFind` | 方法 | FindReplaceController | `src\Editing\FindWidget.cs:499` | 低 |
| `IsHandyControlLoaded` | 方法 | HandyControlCatalog | `src\Editing\HandyCompletion.cs:87` | 低 |
| `OrganizeDocument` | 方法 | ImportOrganizerService | `src\Editing\ImportOrganizerService.cs:146` | 低 |
| `RegisterCodeLensProvider` | 方法 | LanguageFeatureRegistry | `src\Editing\LanguageFeatures.cs:165` | 低 |
| `GetCodeLensProviders` | 方法 | LanguageFeatureRegistry | `src\Editing\LanguageFeatures.cs:170` | 低 |
| `RegisterHoverProvider` | 方法 | LanguageFeatureRegistry | `src\Editing\LanguageFeatures.cs:178` | 低 |
| `RegisterCodeActionProvider` | 方法 | LanguageFeatureRegistry | `src\Editing\LanguageFeatures.cs:191` | 低 |
| `GetCodeActionProviders` | 方法 | LanguageFeatureRegistry | `src\Editing\LanguageFeatures.cs:196` | 低 |
| `ShowHover` | 方法 | HoverManager | `src\Editing\LanguageFeatures.cs:292` | 低 |
| `HideHover` | 方法 | HoverManager | `src\Editing\LanguageFeatures.cs:330` | 低 |
| `Sections` | 属性 | HoverInfo | `src\Editing\LanguageProviders.cs:28` | 低 |
| `GetHover` | 方法 | HoverProvider | `src\Editing\LanguageProviders.cs:47` | 低 |
| `GetActiveSignature` | 方法 | SignatureHelpProvider | `src\Editing\LanguageProviders.cs:166` | 低 |
| `Preselect` | 属性 | CompletionItem | `src\Editing\LanguageProviders.cs:201` | 低 |
| `CommitCharacters` | 属性 | CompletionItem | `src\Editing\LanguageProviders.cs:202` | 低 |
| `GetCompletions` | 方法 | CompletionItemProvider | `src\Editing\LanguageProviders.cs:264` | 低 |
| `DisabledReason` | 属性 | CodeAction | `src\Editing\LanguageProviders.cs:296` | 低 |
| `FormatOnSave` | 属性 | FormatOptions | `src\Editing\LanguageProviders.cs:362` | 低 |
| `FormatOnPaste` | 属性 | FormatOptions | `src\Editing\LanguageProviders.cs:364` | 低 |
| `WrapColumn` | 属性 | FormatOptions | `src\Editing\LanguageProviders.cs:365` | 低 |
| `FormatRange` | 方法 | FormatProvider | `src\Editing\LanguageProviders.cs:443` | 低 |
| `GetFoldingRanges` | 方法 | FoldingRangeProvider | `src\Editing\LanguageProviders.cs:475` | 低 |
| `GetSelectionRange` | 方法 | SelectionRangeProvider | `src\Editing\LanguageProviders.cs:545` | 低 |
| `GetLinks` | 方法 | DocumentLinkProvider | `src\Editing\LanguageProviders.cs:616` | 低 |
| `GetColors` | 方法 | ColorProvider | `src\Editing\LanguageProviders.cs:671` | 低 |
| `ApplyRenames` | 方法 | RenameProvider | `src\Editing\LanguageProviders.cs:785` | 低 |
| `Edits` | 属性 | WorkspaceEdit | `src\Editing\LanguageProviders.cs:811` | 低 |
| `NewPath` | 属性 | FileRenameEdit | `src\Editing\LanguageProviders.cs:819` | 低 |
| `StopWatch` | 方法 | FileSystemWatcherService | `src\Editing\LanguageProviders.cs:848` | 低 |
| `StopAll` | 方法 | FileSystemWatcherService | `src\Editing\LanguageProviders.cs:859` | 低 |
| `SearchGlob` | 方法 | FileSearchService | `src\Editing\LanguageProviders.cs:895` | 低 |
| `Scheme` | 属性 | DocumentFilter | `src\Editing\LanguageProviders.cs:934` | 低 |
| `IndentLines` | 方法 | LispIndentationStrategy | `src\Editing\LispIndentationStrategy.cs:46` | 低 |
| `AddCursorAtOffset` | 方法 | MultiCursorService | `src\Editing\MultiCursorService.cs:239` | 低 |
| `CanExecuteChanged` | 事件 | RelayCommand | `src\Editing\MultiCursorService.cs:428` | 高 |
| `GetKernels` | 方法 | NotebookKernelService | `src\Editing\NotebookEnhanced.cs:125` | 低 |
| `SelectKernel` | 方法 | NotebookKernelService | `src\Editing\NotebookEnhanced.cs:128` | 低 |
| `OnCellOutput` | 事件 | NotebookExecutionService | `src\Editing\NotebookEnhanced.cs:161` | 低 |
| `ExecuteAllCellsAsync` | 方法 | NotebookExecutionService | `src\Editing\NotebookEnhanced.cs:261` | 低 |
| `CancelExecution` | 方法 | NotebookExecutionService | `src\Editing\NotebookEnhanced.cs:268` | 低 |
| `ExportToDib` | 方法 | NotebookSerializerService | `src\Editing\NotebookEnhanced.cs:355` | 低 |
| `GetAllClasses` | 方法 | NxOpenApiBinding | `src\Editing\NxOpenContrib.cs:66` | 低 |
| `GetClassesByModule` | 方法 | NxOpenApiBinding | `src\Editing\NxOpenContrib.cs:67` | 低 |
| `GenerateNxOpenProject` | 方法 | UgProjectTemplate | `src\Editing\NxOpenContrib.cs:81` | 低 |
| `GenerateNxJournalTemplate` | 方法 | UgProjectTemplate | `src\Editing\NxOpenContrib.cs:105` | 低 |
| `GenerateCaeTemplate` | 方法 | UgProjectTemplate | `src\Editing\NxOpenContrib.cs:129` | 低 |
| `AddExpression` | 方法 | NxExpressionEvaluator | `src\Editing\NxOpenContrib.cs:165` | 低 |
| `GetExpressions` | 方法 | NxExpressionEvaluator | `src\Editing\NxOpenContrib.cs:190` | 低 |
| `GetExpression` | 方法 | NxExpressionEvaluator | `src\Editing\NxOpenContrib.cs:191` | 低 |
| `RemoveExpression` | 方法 | NxExpressionEvaluator | `src\Editing\NxOpenContrib.cs:192` | 低 |
| `GenerateNxExpressionCode` | 方法 | NxExpressionEvaluator | `src\Editing\NxOpenContrib.cs:193` | 低 |
| `CreatePoint` | 方法 | NxGeometryHelpers | `src\Editing\NxOpenContrib.cs:206` | 低 |
| `CreateVector` | 方法 | NxGeometryHelpers | `src\Editing\NxOpenContrib.cs:207` | 低 |
| `VectorLength` | 方法 | NxGeometryHelpers | `src\Editing\NxOpenContrib.cs:209` | 低 |
| `DotProduct` | 方法 | NxGeometryHelpers | `src\Editing\NxOpenContrib.cs:210` | 低 |
| `CrossProduct` | 方法 | NxGeometryHelpers | `src\Editing\NxOpenContrib.cs:211` | 低 |
| `IdentityMatrix` | 方法 | NxGeometryHelpers | `src\Editing\NxOpenContrib.cs:216` | 低 |
| `Transform` | 方法 | NxGeometryHelpers | `src\Editing\NxOpenContrib.cs:217` | 低 |
| `GetLayers` | 方法 | NxLayerManager | `src\Editing\NxOpenContrib.cs:231` | 低 |
| `SetSelectable` | 方法 | NxLayerManager | `src\Editing\NxOpenContrib.cs:234` | 低 |
| `SetName` | 方法 | NxLayerManager | `src\Editing\NxOpenContrib.cs:235` | 低 |
| `GenerateLayerCode` | 方法 | NxLayerManager | `src\Editing\NxOpenContrib.cs:236` | 低 |
| `GetEntities` | 方法 | NxSketchManager | `src\Editing\NxOpenContrib.cs:254` | 低 |
| `GenerateSketchCode` | 方法 | NxSketchManager | `src\Editing\NxOpenContrib.cs:256` | 低 |
| `CreatedTime` | 属性 | NxFeature | `src\Editing\NxOpenContrib.cs:275` | 低 |
| `AddFeature` | 方法 | NxFeatureManager | `src\Editing\NxOpenContrib.cs:282` | 低 |
| `RemoveFeature` | 方法 | NxFeatureManager | `src\Editing\NxOpenContrib.cs:283` | 低 |
| `GetFeatures` | 方法 | NxFeatureManager | `src\Editing\NxOpenContrib.cs:284` | 低 |
| `GetByType` | 方法 | NxFeatureManager | `src\Editing\NxOpenContrib.cs:285` | 低 |
| `SuppressFeature` | 方法 | NxFeatureManager | `src\Editing\NxOpenContrib.cs:286` | 低 |
| `UnsuppressFeature` | 方法 | NxFeatureManager | `src\Editing\NxOpenContrib.cs:287` | 低 |
| `GetFeatureTypes` | 方法 | NxFeatureManager | `src\Editing\NxOpenContrib.cs:288` | 低 |
| `IsSuppressed` | 属性 | NxComponent | `src\Editing\NxOpenContrib.cs:295` | 低 |
| `RemoveComponent` | 方法 | NxAssemblyManager | `src\Editing\NxOpenContrib.cs:303` | 低 |
| `GetAllComponents` | 方法 | NxAssemblyManager | `src\Editing\NxOpenContrib.cs:304` | 低 |
| `RemoveView` | 方法 | NxDrawingManager | `src\Editing\NxOpenContrib.cs:322` | 低 |
| `GetViewTypes` | 方法 | NxDrawingManager | `src\Editing\NxOpenContrib.cs:324` | 低 |
| `GetPaperSizes` | 方法 | NxDrawingManager | `src\Editing\NxOpenContrib.cs:325` | 低 |
| `GenerateDrawingCode` | 方法 | NxDrawingManager | `src\Editing\NxOpenContrib.cs:326` | 低 |
| `RemoveConstraint` | 方法 | ParametricDesignAssistant | `src\Editing\NxOpenContrib.cs:342` | 低 |
| `GetConstraints` | 方法 | ParametricDesignAssistant | `src\Editing\NxOpenContrib.cs:343` | 低 |
| `GetConstraintTypes` | 方法 | ParametricDesignAssistant | `src\Editing\NxOpenContrib.cs:344` | 低 |
| `GenerateConstraintCode` | 方法 | ParametricDesignAssistant | `src\Editing\NxOpenContrib.cs:345` | 低 |
| `DetectNx` | 方法 | NxScriptRunner | `src\Editing\NxOpenContrib.cs:361` | 低 |
| `RunJournal` | 方法 | NxScriptRunner | `src\Editing\NxOpenContrib.cs:362` | 低 |
| `RunBatchScript` | 方法 | NxScriptRunner | `src\Editing\NxOpenContrib.cs:363` | 低 |
| `GetMaterials` | 方法 | NxMaterialManager | `src\Editing\NxOpenContrib.cs:377` | 低 |
| `GetMaterial` | 方法 | NxMaterialManager | `src\Editing\NxOpenContrib.cs:378` | 低 |
| `AddMaterial` | 方法 | NxMaterialManager | `src\Editing\NxOpenContrib.cs:379` | 低 |
| `ToolName` | 属性 | NxCamOperation | `src\Editing\NxOpenContrib.cs:386` | 低 |
| `SpindleSpeed` | 属性 | NxCamOperation | `src\Editing\NxOpenContrib.cs:386` | 低 |
| `FeedRate` | 属性 | NxCamOperation | `src\Editing\NxOpenContrib.cs:386` | 低 |
| `DepthOfCut` | 属性 | NxCamOperation | `src\Editing\NxOpenContrib.cs:386` | 低 |
| `Strategy` | 属性 | NxCamOperation | `src\Editing\NxOpenContrib.cs:386` | 低 |
| `AddOperation` | 方法 | NxCamManager | `src\Editing\NxOpenContrib.cs:393` | 低 |
| `GetOperations` | 方法 | NxCamManager | `src\Editing\NxOpenContrib.cs:394` | 低 |
| `GetOperationTypes` | 方法 | NxCamManager | `src\Editing\NxOpenContrib.cs:395` | 低 |
| `GetToolTypes` | 方法 | NxCamManager | `src\Editing\NxOpenContrib.cs:396` | 低 |
| `GenerateGCode` | 方法 | NxCamManager | `src\Editing\NxOpenContrib.cs:397` | 低 |
| `AddParameter` | 方法 | NxPartFamilyManager | `src\Editing\NxOpenContrib.cs:412` | 低 |
| `AddMember` | 方法 | NxPartFamilyManager | `src\Editing\NxOpenContrib.cs:413` | 低 |
| `GeneratePartFamilyCode` | 方法 | NxPartFamilyManager | `src\Editing\NxOpenContrib.cs:416` | 低 |
| `MotionType` | 属性 | NxMotionLink | `src\Editing\NxOpenContrib.cs:423` | 低 |
| `Link1` | 属性 | NxMotionJoint | `src\Editing\NxOpenContrib.cs:424` | 低 |
| `Link2` | 属性 | NxMotionJoint | `src\Editing\NxOpenContrib.cs:424` | 低 |
| `AddLink` | 方法 | NxMotionManager | `src\Editing\NxOpenContrib.cs:432` | 低 |
| `AddJoint` | 方法 | NxMotionManager | `src\Editing\NxOpenContrib.cs:433` | 低 |
| `GetLinks` | 方法 | NxMotionManager | `src\Editing\NxOpenContrib.cs:434` | 低 |
| `GetJoints` | 方法 | NxMotionManager | `src\Editing\NxOpenContrib.cs:435` | 低 |
| `GetJointTypes` | 方法 | NxMotionManager | `src\Editing\NxOpenContrib.cs:436` | 低 |
| `GetMotionTypes` | 方法 | NxMotionManager | `src\Editing\NxOpenContrib.cs:437` | 低 |
| `ElementType` | 属性 | NxFeaMesh | `src\Editing\NxOpenContrib.cs:444` | 低 |
| `NodeCount` | 属性 | NxFeaMesh | `src\Editing\NxOpenContrib.cs:444` | 低 |
| `ElementCount` | 属性 | NxFeaMesh | `src\Editing\NxOpenContrib.cs:444` | 低 |
| `ElementSize` | 属性 | NxFeaMesh | `src\Editing\NxOpenContrib.cs:444` | 低 |
| `Magnitude` | 属性 | NxFeaLoad | `src\Editing\NxOpenContrib.cs:445` | 低 |
| `FixedDofs` | 属性 | NxFeaConstraint | `src\Editing\NxOpenContrib.cs:446` | 低 |
| `GetElementTypes` | 方法 | NxFeaManager | `src\Editing\NxOpenContrib.cs:452` | 低 |
| `GetLoadTypes` | 方法 | NxFeaManager | `src\Editing\NxOpenContrib.cs:453` | 低 |
| `GetConstraintTypes` | 方法 | NxFeaManager | `src\Editing\NxOpenContrib.cs:454` | 低 |
| `GetAnalysisTypes` | 方法 | NxFeaManager | `src\Editing\NxOpenContrib.cs:455` | 低 |
| `GetQualityLevels` | 方法 | NxRenderManager | `src\Editing\NxOpenContrib.cs:468` | 低 |
| `GetLightModes` | 方法 | NxRenderManager | `src\Editing\NxOpenContrib.cs:469` | 低 |
| `GetBackgrounds` | 方法 | NxRenderManager | `src\Editing\NxOpenContrib.cs:470` | 低 |
| `GenerateRenderCode` | 方法 | NxRenderManager | `src\Editing\NxOpenContrib.cs:471` | 低 |
| `GetExportFormats` | 方法 | NxExportManager | `src\Editing\NxOpenContrib.cs:483` | 低 |
| `GenerateExportCode` | 方法 | NxExportManager | `src\Editing\NxOpenContrib.cs:485` | 低 |
| `Cavities` | 属性 | NxMold | `src\Editing\NxOpenContrib.cs:492` | 低 |
| `AddMold` | 方法 | NxToolingManager | `src\Editing\NxOpenContrib.cs:499` | 低 |
| `GetMolds` | 方法 | NxToolingManager | `src\Editing\NxOpenContrib.cs:500` | 低 |
| `GetMoldTypes` | 方法 | NxToolingManager | `src\Editing\NxOpenContrib.cs:501` | 低 |
| `GetMoldComponents` | 方法 | NxToolingManager | `src\Editing\NxOpenContrib.cs:502` | 低 |
| `TimeStep` | 属性 | NxSimulationConfig | `src\Editing\NxOpenContrib.cs:509` | 低 |
| `GetSimulationTypes` | 方法 | NxSimulationManager | `src\Editing\NxOpenContrib.cs:515` | 低 |
| `RunSimulation` | 方法 | NxSimulationManager | `src\Editing\NxOpenContrib.cs:516` | 低 |
| `CartesianToSpherical` | 方法 | CoordinateConverter | `src\Editing\NxOpenContrib.cs:529` | 低 |
| `SphericalToCartesian` | 方法 | CoordinateConverter | `src\Editing\NxOpenContrib.cs:530` | 低 |
| `CartesianToCylindrical` | 方法 | CoordinateConverter | `src\Editing\NxOpenContrib.cs:531` | 低 |
| `CylindricalToCartesian` | 方法 | CoordinateConverter | `src\Editing\NxOpenContrib.cs:532` | 低 |
| `RotateX` | 方法 | CoordinateConverter | `src\Editing\NxOpenContrib.cs:533` | 低 |
| `RotateY` | 方法 | CoordinateConverter | `src\Editing\NxOpenContrib.cs:534` | 低 |
| `RotateZ` | 方法 | CoordinateConverter | `src\Editing\NxOpenContrib.cs:535` | 低 |
| `Translate` | 方法 | CoordinateConverter | `src\Editing\NxOpenContrib.cs:536` | 低 |
| `Nominal` | 属性 | CadTolerance | `src\Editing\NxOpenContrib.cs:544` | 低 |
| `Upper` | 属性 | CadTolerance | `src\Editing\NxOpenContrib.cs:544` | 低 |
| `GetTolerances` | 方法 | CadToleranceAnalyzer | `src\Editing\NxOpenContrib.cs:553` | 低 |
| `GetToleranceTypes` | 方法 | CadToleranceAnalyzer | `src\Editing\NxOpenContrib.cs:554` | 低 |
| `WorstCaseAnalysis` | 方法 | CadToleranceAnalyzer | `src\Editing\NxOpenContrib.cs:555` | 低 |
| `RssAnalysis` | 方法 | CadToleranceAnalyzer | `src\Editing\NxOpenContrib.cs:556` | 低 |
| `GetTotalWeight` | 方法 | BomGenerator | `src\Editing\NxOpenContrib.cs:572` | 低 |
| `GenerateBomTable` | 方法 | BomGenerator | `src\Editing\NxOpenContrib.cs:574` | 低 |
| `GenerateBomCsv` | 方法 | BomGenerator | `src\Editing\NxOpenContrib.cs:583` | 低 |
| `ValidateGeometry` | 方法 | CadModelValidator | `src\Editing\NxOpenContrib.cs:597` | 低 |
| `GetValidationRules` | 方法 | CadModelValidator | `src\Editing\NxOpenContrib.cs:608` | 低 |
| `GetSegments` | 方法 | CadPipelineManager | `src\Editing\NxOpenContrib.cs:623` | 低 |
| `GetPipeMaterials` | 方法 | CadPipelineManager | `src\Editing\NxOpenContrib.cs:625` | 低 |
| `GetFluids` | 方法 | CadPipelineManager | `src\Editing\NxOpenContrib.cs:626` | 低 |
| `GeneratePidCode` | 方法 | CadPipelineManager | `src\Editing\NxOpenContrib.cs:627` | 低 |
| `Entries` | 属性 | PerformanceService | `src\Editing\PerformanceDiagnosticsEnhanced.cs:55` | 低 |
| `StartupPhases` | 属性 | PerformanceService | `src\Editing\PerformanceDiagnosticsEnhanced.cs:56` | 低 |
| `MeasureAction` | 方法 | PerformanceService | `src\Editing\PerformanceDiagnosticsEnhanced.cs:96` | 低 |
| `RecordStartupPhase` | 方法 | PerformanceService | `src\Editing\PerformanceDiagnosticsEnhanced.cs:120` | 低 |
| `ExportToJson` | 方法 | PerformanceService | `src\Editing\PerformanceDiagnosticsEnhanced.cs:164` | 低 |
| `StartMonitoring` | 方法 | MemoryMonitorService | `src\Editing\PerformanceDiagnosticsEnhanced.cs:244` | 低 |
| `StopMonitoring` | 方法 | MemoryMonitorService | `src\Editing\PerformanceDiagnosticsEnhanced.cs:251` | 低 |
| `GetMemoryTrend` | 方法 | MemoryMonitorService | `src\Editing\PerformanceDiagnosticsEnhanced.cs:288` | 低 |
| `ForceGc` | 方法 | MemoryMonitorService | `src\Editing\PerformanceDiagnosticsEnhanced.cs:296` | 低 |
| `IsProfiling` | 属性 | FlameGraphCollector | `src\Editing\PerformanceDiagnosticsEnhanced.cs:335` | 低 |
| `Samples` | 属性 | FlameGraphCollector | `src\Editing\PerformanceDiagnosticsEnhanced.cs:336` | 低 |
| `StartProfiling` | 方法 | FlameGraphCollector | `src\Editing\PerformanceDiagnosticsEnhanced.cs:342` | 低 |
| `StopProfiling` | 方法 | FlameGraphCollector | `src\Editing\PerformanceDiagnosticsEnhanced.cs:351` | 低 |
| `AddSample` | 方法 | FlameGraphCollector | `src\Editing\PerformanceDiagnosticsEnhanced.cs:360` | 低 |
| `ExportFlameGraphJson` | 方法 | FlameGraphCollector | `src\Editing\PerformanceDiagnosticsEnhanced.cs:412` | 低 |
| `GetNames` | 方法 | ProblemPatternRegistry | `src\Editing\ProblemsContrib.cs:88` | 低 |
| `FileLocation` | 属性 | ProblemMatcher | `src\Editing\ProblemsContrib.cs:103` | 低 |
| `WatchedTaskBeginsRegExp` | 属性 | ProblemMatcher | `src\Editing\ProblemsContrib.cs:104` | 低 |
| `WatchedTaskEndsRegExp` | 属性 | ProblemMatcher | `src\Editing\ProblemsContrib.cs:105` | 低 |
| `GetNames` | 方法 | ProblemMatcherRegistry | `src\Editing\ProblemsContrib.cs:125` | 低 |
| `GetErrorCount` | 方法 | MarkerService | `src\Editing\ProblemsContrib.cs:312` | 低 |
| `GetWarningCount` | 方法 | MarkerService | `src\Editing\ProblemsContrib.cs:313` | 低 |
| `GetCollection` | 方法 | MarkerService | `src\Editing\ProblemsContrib.cs:314` | 低 |
| `FormatAggregate` | 方法 | ErrorFormatter | `src\Editing\ProblemsContrib.cs:401` | 低 |
| `IsNative` | 属性 | StackFrameInfo | `src\Editing\ProblemsContrib.cs:421` | 低 |
| `GetFirstExternalFrame` | 方法 | StackTraceParser | `src\Editing\ProblemsContrib.cs:452` | 低 |
| `OnInfo` | 属性 | ErrorHandlerService | `src\Editing\ProblemsContrib.cs:469` | 低 |
| `HandleNonFatal` | 方法 | ErrorHandlerService | `src\Editing\ProblemsContrib.cs:483` | 低 |
| `ClearHistory` | 方法 | ErrorHandlerService | `src\Editing\ProblemsContrib.cs:489` | 低 |
| `GetCrashReports` | 方法 | CrashReporter | `src\Editing\ProblemsContrib.cs:543` | 低 |
| `LoadCrashReport` | 方法 | CrashReporter | `src\Editing\ProblemsContrib.cs:544` | 低 |
| `ClearReports` | 方法 | CrashReporter | `src\Editing\ProblemsContrib.cs:545` | 低 |
| `GetSavedStateIds` | 方法 | RecoveryService | `src\Editing\ProblemsContrib.cs:634` | 低 |
| `ClearState` | 方法 | RecoveryService | `src\Editing\ProblemsContrib.cs:635` | 低 |
| `ClearAllStates` | 方法 | RecoveryService | `src\Editing\ProblemsContrib.cs:636` | 低 |
| `EnterSafeMode` | 方法 | SafeModeService | `src\Editing\ProblemsContrib.cs:651` | 低 |
| `ExitSafeMode` | 方法 | SafeModeService | `src\Editing\ProblemsContrib.cs:659` | 低 |
| `RestartInSafeMode` | 方法 | SafeModeService | `src\Editing\ProblemsContrib.cs:667` | 低 |
| `RegisterAction` | 方法 | QuickFixService | `src\Editing\ProblemsContrib.cs:712` | 低 |
| `ExecuteAction` | 方法 | QuickFixService | `src\Editing\ProblemsContrib.cs:732` | 低 |
| `Suppress` | 方法 | ErrorSuppressService | `src\Editing\ProblemsContrib.cs:782` | 低 |
| `Unsuppress` | 方法 | ErrorSuppressService | `src\Editing\ProblemsContrib.cs:788` | 低 |
| `IsSuppressed` | 方法 | ErrorSuppressService | `src\Editing\ProblemsContrib.cs:793` | 低 |
| `GetRules` | 方法 | ErrorSuppressService | `src\Editing\ProblemsContrib.cs:801` | 低 |
| `TrackCustomEvent` | 方法 | ErrorTelemetryService | `src\Editing\ProblemsContrib.cs:832` | 低 |
| `GetEvents` | 方法 | ErrorTelemetryService | `src\Editing\ProblemsContrib.cs:840` | 低 |
| `ClearEvents` | 方法 | ErrorTelemetryService | `src\Editing\ProblemsContrib.cs:841` | 低 |
| `GetRecentLogs` | 方法 | ErrorLogger | `src\Editing\ProblemsContrib.cs:897` | 低 |
| `ClearLogs` | 方法 | ErrorLogger | `src\Editing\ProblemsContrib.cs:908` | 低 |
| `GetChannelNames` | 方法 | OutputService | `src\Editing\ProblemsContrib.cs:962` | 低 |
| `GetSeverityIcon` | 方法 | DiagnosticTagRenderer | `src\Editing\ProblemsContrib.cs:1027` | 低 |
| `FormatSquigglyText` | 方法 | DiagnosticTagRenderer | `src\Editing\ProblemsContrib.cs:1038` | 低 |
| `ShowHints` | 属性 | DiagnosticFilterOptions | `src\Editing\ProblemsContrib.cs:1097` | 低 |
| `StartMonitoring` | 方法 | TaskProblemMonitor | `src\Editing\ProblemsContrib.cs:1138` | 低 |
| `ProcessOutput` | 方法 | TaskProblemMonitor | `src\Editing\ProblemsContrib.cs:1145` | 低 |
| `StopMonitoring` | 方法 | TaskProblemMonitor | `src\Editing\ProblemsContrib.cs:1150` | 低 |
| `GetProblems` | 方法 | TaskProblemMonitor | `src\Editing\ProblemsContrib.cs:1151` | 低 |
| `ClearProblems` | 方法 | TaskProblemMonitor | `src\Editing\ProblemsContrib.cs:1152` | 低 |
| `PreviewReplace` | 方法 | RegexReplacePreviewService | `src\Editing\RegexReplacePreviewService.cs:44` | 低 |
| `ApplyReplace` | 方法 | RegexReplacePreviewService | `src\Editing\RegexReplacePreviewService.cs:84` | 低 |
| `LastCommit` | 属性 | GitBranchInfo | `src\Editing\ScmContrib.cs:29` | 低 |
| `Draw` | 方法 | InlineDiffDecorator | `src\Editing\ScmContrib.cs:494` | 低 |
| `Draw` | 方法 | GitBlameDecorator | `src\Editing\ScmContrib.cs:584` | 低 |
| `StatusLetter` | 属性 | GitChange | `src\Editing\ScmEnhanced.cs:34` | 低 |
| `IsBinary` | 属性 | FileDiff | `src\Editing\ScmEnhanced.cs:92` | 低 |
| `IsAdded` | 属性 | FileDiff | `src\Editing\ScmEnhanced.cs:93` | 低 |
| `GetRepoRoot` | 方法 | GitCommandRunner | `src\Editing\ScmEnhanced.cs:140` | 高 |
| `RepoRoot` | 属性 | ScmEnhancedService | `src\Editing\ScmEnhanced.cs:173` | 低 |
| `GetStatus` | 方法 | ScmEnhancedService | `src\Editing\ScmEnhanced.cs:188` | 低 |
| `StageFile` | 方法 | ScmEnhancedService | `src\Editing\ScmEnhanced.cs:239` | 低 |
| `UnstageFile` | 方法 | ScmEnhancedService | `src\Editing\ScmEnhanced.cs:247` | 低 |
| `DiscardChanges` | 方法 | ScmEnhancedService | `src\Editing\ScmEnhanced.cs:271` | 低 |
| `GetFileDiff` | 方法 | ScmEnhancedService | `src\Editing\ScmEnhanced.cs:279` | 低 |
| `GetBlame` | 方法 | ScmEnhancedService | `src\Editing\ScmEnhanced.cs:350` | 低 |
| `GetBranches` | 方法 | ScmEnhancedService | `src\Editing\ScmEnhanced.cs:387` | 低 |
| `GetLog` | 方法 | ScmEnhancedService | `src\Editing\ScmEnhanced.cs:410` | 低 |
| `FromFileDiff` | 方法 | InlineDiffModel | `src\Editing\ScmEnhanced.cs:441` | 低 |
| `GetLineModification` | 方法 | InlineDiffModel | `src\Editing\ScmEnhanced.cs:454` | 低 |
| `Decoration` | 属性 | ScmChange | `src\Editing\ScmService.cs:35` | 低 |
| `HasMergeConflict` | 属性 | ScmRepository | `src\Editing\ScmService.cs:65` | 低 |
| `GetBranches` | 方法 | ScmService | `src\Editing\ScmService.cs:205` | 低 |
| `GenerateUnifiedDiff` | 方法 | DiffService | `src\Editing\ScmService.cs:305` | 低 |
| `FindByPrefix` | 方法 | SnippetService | `src\Editing\ScmService.cs:391` | 低 |
| `ExpandSnippet` | 方法 | SnippetService | `src\Editing\ScmService.cs:396` | 低 |
| `AddSnippet` | 方法 | SnippetService | `src\Editing\ScmService.cs:407` | 低 |
| `RemoveSnippet` | 方法 | SnippetService | `src\Editing\ScmService.cs:408` | 低 |
| `ExportToJson` | 方法 | SnippetService | `src\Editing\ScmService.cs:410` | 低 |
| `IconUrl` | 属性 | MarketplaceExtension | `src\Editing\ScmService.cs:446` | 低 |
| `RepositoryUrl` | 属性 | MarketplaceExtension | `src\Editing\ScmService.cs:447` | 低 |
| `GetCategories` | 方法 | ExtensionMarketplace | `src\Editing\ScmService.cs:503` | 低 |
| `GetInstalled` | 方法 | ExtensionMarketplace | `src\Editing\ScmService.cs:531` | 低 |
| `GetRecommended` | 方法 | ExtensionMarketplace | `src\Editing\ScmService.cs:533` | 低 |
| `RecordSave` | 方法 | TimelineService | `src\Editing\ScmService.cs:563` | 低 |
| `GetGlobalTimeline` | 方法 | TimelineService | `src\Editing\ScmService.cs:588` | 低 |
| `RestoreFromEntry` | 方法 | TimelineService | `src\Editing\ScmService.cs:593` | 低 |
| `ClearHistory` | 方法 | TimelineService | `src\Editing\ScmService.cs:598` | 低 |
| `GetTrackedFiles` | 方法 | TimelineService | `src\Editing\ScmService.cs:603` | 低 |
| `GetIncomingCalls` | 方法 | CallHierarchyService | `src\Editing\ScmService.cs:630` | 低 |
| `GetOutgoingCalls` | 方法 | CallHierarchyService | `src\Editing\ScmService.cs:661` | 低 |
| `GetTypeHierarchy` | 方法 | TypeHierarchyService | `src\Editing\ScmService.cs:732` | 低 |
| `PreserveFocus` | 属性 | WebviewPanel | `src\Editing\ScmService.cs:793` | 低 |
| `GetStatusColor` | 方法 | DebugStatusBar | `src\Editing\ScmService.cs:896` | 低 |
| `GetGroups` | 方法 | EditorGroupManager | `src\Editing\ScmService.cs:952` | 低 |
| `SetActiveGroup` | 方法 | EditorGroupManager | `src\Editing\ScmService.cs:966` | 低 |
| `CloseGroup` | 方法 | EditorGroupManager | `src\Editing\ScmService.cs:973` | 低 |
| `CloseFile` | 方法 | EditorGroupManager | `src\Editing\ScmService.cs:997` | 低 |
| `GetAllOpenFiles` | 方法 | EditorGroupManager | `src\Editing\ScmService.cs:1006` | 低 |
| `GetWorkspaceSymbols` | 方法 | SymbolProvider | `src\Editing\ScmService.cs:1207` | 低 |
| `FindSymbol` | 方法 | SymbolProvider | `src\Editing\ScmService.cs:1228` | 低 |
| `ResultCount` | 属性 | SearchHistoryEntry | `src\Editing\SearchEnhanced.cs:364` | 低 |
| `AddSearch` | 方法 | SearchHistoryService | `src\Editing\SearchEnhanced.cs:380` | 低 |
| `AddInclude` | 方法 | SearchHistoryService | `src\Editing\SearchEnhanced.cs:387` | 低 |
| `AddExclude` | 方法 | SearchHistoryService | `src\Editing\SearchEnhanced.cs:388` | 低 |
| `AddReplace` | 方法 | SearchHistoryService | `src\Editing\SearchEnhanced.cs:389` | 低 |
| `GetSearchHistory` | 方法 | SearchHistoryService | `src\Editing\SearchEnhanced.cs:391` | 低 |
| `GetIncludeHistory` | 方法 | SearchHistoryService | `src\Editing\SearchEnhanced.cs:392` | 低 |
| `GetExcludeHistory` | 方法 | SearchHistoryService | `src\Editing\SearchEnhanced.cs:393` | 低 |
| `GetReplaceHistory` | 方法 | SearchHistoryService | `src\Editing\SearchEnhanced.cs:394` | 低 |
| `HasChange` | 属性 | ReplacePreviewItem | `src\Editing\SearchEnhanced.cs:420` | 低 |
| `BuildPreview` | 方法 | ReplacePreviewBuilder | `src\Editing\SearchEnhanced.cs:431` | 低 |
| `ComputeIndent` | 方法 | SmartIndentEnhancedService | `src\Editing\SmartIndentEnhanced.cs:35` | 低 |
| `Regexp` | 字段 | SnippetTransform | `src\Editing\SnippetParser.cs:157` | 低 |
| `KnownVariables` | 字段 | SnippetVariableResolver | `src\Editing\SnippetParser.cs:373` | 低 |
| `NextSnippetPlaceholderTabStop` | 方法 | SnippetSession | `src\Editing\SnippetParser.cs:496` | 低 |
| `PreviousSnippetPlaceholderTabStop` | 方法 | SnippetSession | `src\Editing\SnippetParser.cs:509` | 低 |
| `Preselect` | 属性 | SuggestItem | `src\Editing\SuggestWidget.cs:30` | 低 |
| `HasItems` | 属性 | CompletionModel | `src\Editing\SuggestWidget.cs:86` | 低 |
| `Widget` | 属性 | SuggestController | `src\Editing\SuggestWidget.cs:326` | 低 |
| `SetProvider` | 方法 | SuggestController | `src\Editing\SuggestWidget.cs:336` | 低 |
| `HandleKey` | 方法 | SuggestController | `src\Editing\SuggestWidget.cs:403` | 低 |
| `FindByPrefix` | 方法 | SurroundWithService | `src\Editing\SurroundWithService.cs:119` | 低 |
| `Surround` | 方法 | SurroundWithService | `src\Editing\SurroundWithService.cs:125` | 低 |
| `Capabilities` | 属性 | TerminalCapabilityStore | `src\Editing\TerminalEnhanced.cs:47` | 低 |
| `ITerm` | 字段 | ShellIntegrationOscPs | `src\Editing\TerminalEnhanced.cs:69` | 低 |
| `CurrentCwd` | 属性 | ShellIntegrationParser | `src\Editing\TerminalEnhanced.cs:101` | 低 |
| `PendingCommand` | 属性 | ShellIntegrationParser | `src\Editing\TerminalEnhanced.cs:102` | 高 |
| `GetPromptDecorationScript` | 方法 | ShellIntegrationParser | `src\Editing\TerminalEnhanced.cs:174` | 低 |
| `GetCwd` | 方法 | ShellIntegrationServiceEnhanced | `src\Editing\TerminalEnhanced.cs:238` | 低 |
| `GetCommandHistory` | 方法 | ShellIntegrationServiceEnhanced | `src\Editing\TerminalEnhanced.cs:239` | 高 |
| `SearchHistory` | 方法 | ShellIntegrationServiceEnhanced | `src\Editing\TerminalEnhanced.cs:241` | 低 |
| `ClearHistory` | 方法 | ShellIntegrationServiceEnhanced | `src\Editing\TerminalEnhanced.cs:243` | 低 |
| `HadError` | 属性 | TerminalCommandRecord | `src\Editing\TerminalEnhanced.cs:258` | 高 |
| `FindLinks` | 方法 | EnhancedTerminalLinkProvider | `src\Editing\TerminalEnhanced.cs:293` | 低 |
| `ActivateLink` | 方法 | EnhancedTerminalLinkProvider | `src\Editing\TerminalEnhanced.cs:328` | 低 |
| `StartProcess` | 方法 | TerminalProcessManager | `src\Editing\TerminalEnhanced.cs:379` | 低 |
| `SendCtrlC` | 方法 | TerminalProcessManager | `src\Editing\TerminalEnhanced.cs:420` | 低 |
| `KillProcess` | 方法 | TerminalProcessManager | `src\Editing\TerminalEnhanced.cs:422` | 低 |
| `GetActiveProcesses` | 方法 | TerminalProcessManager | `src\Editing\TerminalEnhanced.cs:431` | 低 |
| `GetProcess` | 方法 | TerminalProcessManager | `src\Editing\TerminalEnhanced.cs:432` | 低 |
| `CleanupExited` | 方法 | TerminalProcessManager | `src\Editing\TerminalEnhanced.cs:434` | 低 |
| `GetRecent` | 方法 | TerminalHistoryService | `src\Editing\TerminalEnhanced.cs:462` | 低 |
| `GetFrequentCommands` | 方法 | TerminalHistoryService | `src\Editing\TerminalEnhanced.cs:464` | 高 |
| `Terminals` | 属性 | TerminalPanelService | `src\Editing\TerminalEnhanced.cs:524` | 低 |
| `ActiveTerminalId` | 属性 | TerminalPanelService | `src\Editing\TerminalEnhanced.cs:525` | 低 |
| `DisposeTerminal` | 方法 | TerminalPanelService | `src\Editing\TerminalEnhanced.cs:537` | 低 |
| `SetActive` | 方法 | TerminalPanelService | `src\Editing\TerminalEnhanced.cs:544` | 低 |
| `GetProfiles` | 方法 | TerminalProfileService | `src\Editing\TerminalTestContrib.cs:57` | 低 |
| `GetProfile` | 方法 | TerminalProfileService | `src\Editing\TerminalTestContrib.cs:58` | 低 |
| `AddProfile` | 方法 | TerminalProfileService | `src\Editing\TerminalTestContrib.cs:59` | 低 |
| `FindLinks` | 方法 | TerminalLinkProvider | `src\Editing\TerminalTestContrib.cs:69` | 低 |
| `Prepend` | 方法 | EnvironmentVariableCollection | `src\Editing\TerminalTestContrib.cs:88` | 低 |
| `IsEvaluating` | 属性 | WatchExpression | `src\Editing\TerminalTestContrib.cs:155` | 低 |
| `StartSession` | 方法 | DebugAdapterManagerExtended | `src\Editing\TerminalTestContrib.cs:169` | 低 |
| `StopSession` | 方法 | DebugAdapterManagerExtended | `src\Editing\TerminalTestContrib.cs:170` | 低 |
| `GetCallStack` | 方法 | DebugAdapterManagerExtended | `src\Editing\TerminalTestContrib.cs:175` | 低 |
| `GetAdapters` | 方法 | DebugAdapterDescriptorFactory | `src\Editing\TerminalTestContrib.cs:184` | 低 |
| `RegisterAdapter` | 方法 | DebugAdapterDescriptorFactory | `src\Editing\TerminalTestContrib.cs:185` | 低 |
| `GetProfiles` | 方法 | TestControllerExtended | `src\Editing\TerminalTestContrib.cs:205` | 低 |
| `GetCoverage` | 方法 | TestControllerExtended | `src\Editing\TerminalTestContrib.cs:206` | 低 |
| `AddCoverage` | 方法 | TestControllerExtended | `src\Editing\TerminalTestContrib.cs:207` | 低 |
| `ExecuteCell` | 方法 | NotebookService | `src\Editing\TerminalTestContrib.cs:252` | 低 |
| `IsEdited` | 属性 | Comment | `src\Editing\TerminalTestContrib.cs:255` | 低 |
| `CreateThread` | 方法 | CommentService | `src\Editing\TerminalTestContrib.cs:265` | 低 |
| `GetThreads` | 方法 | CommentService | `src\Editing\TerminalTestContrib.cs:266` | 低 |
| `AddComment` | 方法 | CommentService | `src\Editing\TerminalTestContrib.cs:267` | 低 |
| `ResolveThread` | 方法 | CommentService | `src\Editing\TerminalTestContrib.cs:268` | 低 |
| `DeleteThread` | 方法 | CommentService | `src\Editing\TerminalTestContrib.cs:269` | 低 |
| `GetProfiles` | 方法 | SettingsProfileService | `src\Editing\TerminalTestContrib.cs:285` | 低 |
| `SwitchProfile` | 方法 | SettingsProfileService | `src\Editing\TerminalTestContrib.cs:287` | 低 |
| `CreateProfile` | 方法 | SettingsProfileService | `src\Editing\TerminalTestContrib.cs:288` | 低 |
| `IsOptional` | 属性 | ExtensionDependency | `src\Editing\TerminalTestContrib.cs:306` | 低 |
| `GetRecommendedExtensions` | 方法 | ExtensionRecommendationService | `src\Editing\TerminalTestContrib.cs:316` | 低 |
| `GetLineDiffs` | 方法 | QuickDiffService | `src\Editing\TerminalTestContrib.cs:329` | 低 |
| `GetEditorFor` | 方法 | CustomEditorProvider | `src\Editing\TerminalTestContrib.cs:341` | 低 |
| `RegisterEditor` | 方法 | CustomEditorProvider | `src\Editing\TerminalTestContrib.cs:342` | 低 |
| `GetAllEditors` | 方法 | CustomEditorProvider | `src\Editing\TerminalTestContrib.cs:343` | 低 |
| `Draw` | 方法 | TextMarkerService | `src\Editing\TextMarkerService.cs:67` | 低 |
| `BuildHierarchy` | 方法 | TypeHierarchyEnhancedService | `src\Editing\TypeHierarchyEnhanced.cs:50` | 低 |
| `SetBasePosition` | 方法 | WordDistance | `src\Editing\WordPartOperations.cs:139` | 低 |
| `CurrentWord` | 属性 | WordContextTracker | `src\Editing\WordPartOperations.cs:163` | 低 |
| `WordStart` | 属性 | WordContextTracker | `src\Editing\WordPartOperations.cs:164` | 低 |
| `WordEnd` | 属性 | WordContextTracker | `src\Editing\WordPartOperations.cs:165` | 低 |
| `GetProfiles` | 方法 | TerminalServiceEnhanced | `src\Editing\WorkbenchContribAdmin.cs:222` | 低 |
| `KillAll` | 方法 | TerminalServiceEnhanced | `src\Editing\WorkbenchContribAdmin.cs:241` | 低 |
| `TagFile` | 方法 | TagsService | `src\Editing\WorkbenchContribAdmin.cs:513` | 低 |
| `RemoveTag` | 方法 | TagsService | `src\Editing\WorkbenchContribAdmin.cs:514` | 低 |
| `GetTagsForFile` | 方法 | TagsService | `src\Editing\WorkbenchContribAdmin.cs:516` | 低 |
| `RequestRestart` | 方法 | Relauncher | `src\Editing\WorkbenchContribAdmin.cs:529` | 低 |
| `ShowAlert` | 方法 | EmergencyAlertService | `src\Editing\WorkbenchContribAdmin.cs:644` | 低 |
| `ShouldDownload` | 方法 | MeteredConnectionService | `src\Editing\WorkbenchContribAdmin.cs:677` | 低 |
| `NotifyMetered` | 方法 | MeteredConnectionService | `src\Editing\WorkbenchContribAdmin.cs:678` | 低 |
| `Unlock` | 方法 | ScrollLockService | `src\Editing\WorkbenchContribAdmin.cs:712` | 低 |
| `RemoveAgent` | 方法 | RemoteCodingAgentService | `src\Editing\WorkbenchContribAdvanced.cs:463` | 低 |
| `OnRecognized` | 属性 | SpeechService | `src\Editing\WorkbenchContribAdvanced.cs:523` | 低 |
| `StartListening` | 方法 | SpeechService | `src\Editing\WorkbenchContribAdvanced.cs:526` | 低 |
| `StopListening` | 方法 | SpeechService | `src\Editing\WorkbenchContribAdvanced.cs:534` | 低 |
| `StopSpeaking` | 方法 | SpeechService | `src\Editing\WorkbenchContribAdvanced.cs:547` | 低 |
| `OnAgentResponse` | 方法 | AgentsVoiceService | `src\Editing\WorkbenchContribAdvanced.cs:567` | 低 |
| `OnAgentStart` | 方法 | AgentsVoiceService | `src\Editing\WorkbenchContribAdvanced.cs:572` | 低 |
| `OnAgentComplete` | 方法 | AgentsVoiceService | `src\Editing\WorkbenchContribAdvanced.cs:577` | 低 |
| `CreateSession` | 方法 | AgentSessionManager | `src\Editing\WorkbenchContribAdvanced.cs:605` | 低 |
| `ShownAt` | 属性 | WelcomeBanner | `src\Editing\WorkbenchContribAdvanced.cs:628` | 低 |
| `ShowBanner` | 方法 | WelcomeBannerService | `src\Editing\WorkbenchContribAdvanced.cs:639` | 低 |
| `GetBanners` | 方法 | WelcomeBannerService | `src\Editing\WorkbenchContribAdvanced.cs:646` | 低 |
| `RegisterView` | 方法 | WelcomeViewsProvider | `src\Editing\WorkbenchContribAdvanced.cs:820` | 低 |
| `TrackEdit` | 方法 | EditTelemetryService | `src\Editing\WorkbenchContribAdvanced.cs:837` | 低 |
| `TrackSave` | 方法 | EditTelemetryService | `src\Editing\WorkbenchContribAdvanced.cs:838` | 低 |
| `TrackCompletion` | 方法 | EditTelemetryService | `src\Editing\WorkbenchContribAdvanced.cs:839` | 低 |
| `GetEditCounts` | 方法 | EditTelemetryService | `src\Editing\WorkbenchContribAdvanced.cs:840` | 低 |
| `SessionDuration` | 属性 | EditTelemetryService | `src\Editing\WorkbenchContribAdvanced.cs:841` | 低 |
| `ExportToJson` | 方法 | KeybindingsExportService | `src\Editing\WorkbenchContribAdvanced.cs:854` | 低 |
| `ExportToCsv` | 方法 | KeybindingsExportService | `src\Editing\WorkbenchContribAdvanced.cs:868` | 低 |
| `Connect` | 方法 | RemoteTunnelService | `src\Editing\WorkbenchContribAdvanced.cs:889` | 低 |
| `Disconnect` | 方法 | RemoteTunnelService | `src\Editing\WorkbenchContribAdvanced.cs:898` | 低 |
| `Animations` | 属性 | ModernUIService | `src\Editing\WorkbenchContribAdvanced.cs:974` | 低 |
| `ApplyModernStyle` | 方法 | ModernUIService | `src\Editing\WorkbenchContribAdvanced.cs:978` | 低 |
| `CreateFadeIn` | 方法 | ModernUIService | `src\Editing\WorkbenchContribAdvanced.cs:987` | 低 |
| `CreateFadeOut` | 方法 | ModernUIService | `src\Editing\WorkbenchContribAdvanced.cs:988` | 低 |
| `SetSize` | 方法 | SashService | `src\Editing\WorkbenchContribAdvanced.cs:1004` | 低 |
| `Paginate` | 方法 | ListService | `src\Editing\WorkbenchContribAdvanced.cs:1020` | 低 |
| `OpenedAt` | 属性 | WorkspaceInfo | `src\Editing\WorkbenchContribAdvanced.cs:1077` | 低 |
| `OpenWorkspace` | 方法 | WorkspaceService | `src\Editing\WorkbenchContribAdvanced.cs:1089` | 低 |
| `CloseWorkspace` | 方法 | WorkspaceService | `src\Editing\WorkbenchContribAdvanced.cs:1098` | 低 |
| `GetRecent` | 方法 | WorkspaceService | `src\Editing\WorkbenchContribAdvanced.cs:1099` | 低 |
| `AddFolder` | 方法 | WorkspaceService | `src\Editing\WorkbenchContribAdvanced.cs:1100` | 低 |
| `RemoveFolder` | 方法 | WorkspaceService | `src\Editing\WorkbenchContribAdvanced.cs:1101` | 低 |
| `SaveWorkspace` | 方法 | WorkspacesService | `src\Editing\WorkbenchContribAdvanced.cs:1115` | 低 |
| `GetSavedWorkspaces` | 方法 | WorkspacesService | `src\Editing\WorkbenchContribAdvanced.cs:1116` | 低 |
| `DeleteWorkspace` | 方法 | WorkspacesService | `src\Editing\WorkbenchContribAdvanced.cs:1117` | 低 |
| `GetWorkspace` | 方法 | WorkspacesService | `src\Editing\WorkbenchContribAdvanced.cs:1118` | 低 |
| `GetPanels` | 方法 | WebviewPanelService | `src\Editing\WorkbenchContribAdvanced.cs:1159` | 低 |
| `RemoveItem` | 方法 | StatusbarService | `src\Editing\WorkbenchContribCore.cs:697` | 低 |
| `HasBreakpoint` | 方法 | BreakpointDecorator | `src\Editing\WorkbenchContribExtras.cs:899` | 低 |
| `GetBreakpointLines` | 方法 | BreakpointDecorator | `src\Editing\WorkbenchContribExtras.cs:903` | 低 |
| `SetProblems` | 方法 | ProblemsPanelEnhanced | `src\Editing\WorkbenchContribExtras.cs:1479` | 低 |
| `AddProblem` | 方法 | ProblemsPanelEnhanced | `src\Editing\WorkbenchContribExtras.cs:1491` | 低 |
| `AddNotification` | 方法 | NotificationCenterWindow | `src\Editing\WorkbenchContribExtras.cs:2899` | 低 |
| `SetWorkspacePath` | 方法 | ConfigurationService | `src\Editing\WorkbenchContribExtras.cs:3099` | 低 |
| `GetTasks` | 方法 | TaskSystem | `src\Editing\WorkbenchContribUI.cs:69` | 低 |
| `GetByGroup` | 方法 | TaskSystem | `src\Editing\WorkbenchContribUI.cs:70` | 低 |
| `AddTask` | 方法 | TaskSystem | `src\Editing\WorkbenchContribUI.cs:72` | 低 |
| `RemoveTask` | 方法 | TaskSystem | `src\Editing\WorkbenchContribUI.cs:73` | 低 |
| `SaveTasksJson` | 方法 | TaskSystem | `src\Editing\WorkbenchContribUI.cs:100` | 低 |
| `GetConfigurations` | 方法 | DebugAdapterManager | `src\Editing\WorkbenchContribUI.cs:261` | 低 |
| `AddConfiguration` | 方法 | DebugAdapterManager | `src\Editing\WorkbenchContribUI.cs:262` | 低 |
| `RemoveConfiguration` | 方法 | DebugAdapterManager | `src\Editing\WorkbenchContribUI.cs:263` | 低 |
| `StartDebugging` | 方法 | DebugAdapterManager | `src\Editing\WorkbenchContribUI.cs:264` | 低 |
| `StopDebugging` | 方法 | DebugAdapterManager | `src\Editing\WorkbenchContribUI.cs:265` | 低 |
| `ClearBreakpoints` | 方法 | DebugAdapterManager | `src\Editing\WorkbenchContribUI.cs:274` | 低 |
| `GenerateLaunchJson` | 方法 | DebugAdapterManager | `src\Editing\WorkbenchContribUI.cs:276` | 低 |
| `GetCodeLenses` | 方法 | CodeLensProvider | `src\Editing\WorkbenchContribUI.cs:311` | 低 |
| `GetBreadcrumbs` | 方法 | BreadcrumbProvider | `src\Editing\WorkbenchContribUI.cs:343` | 低 |
| `GetOutline` | 方法 | DocumentOutlineProvider | `src\Editing\WorkbenchContribUI.cs:390` | 低 |
| `AddProblem` | 方法 | ProblemsPanel | `src\Editing\WorkbenchContribUI.cs:485` | 低 |
| `AddProblems` | 方法 | ProblemsPanel | `src\Editing\WorkbenchContribUI.cs:486` | 低 |
| `ActiveChannel` | 属性 | OutputPanelManager | `src\Editing\WorkbenchContribUI.cs:507` | 低 |
| `GetChannelNames` | 方法 | OutputPanelManager | `src\Editing\WorkbenchContribUI.cs:511` | 低 |
| `WriteTo` | 方法 | OutputPanelManager | `src\Editing\WorkbenchContribUI.cs:512` | 低 |
| `ClearChannel` | 方法 | OutputPanelManager | `src\Editing\WorkbenchContribUI.cs:513` | 低 |
| `SetFiles` | 方法 | QuickOpenWindow | `src\Editing\WorkbenchContribUI.cs:645` | 低 |
| `SearchFiles` | 方法 | FileExplorerService | `src\Editing\WorkbenchContribUI.cs:709` | 低 |
| `DiscoverTests` | 方法 | TestExplorerService | `src\Editing\WorkbenchContribUI.cs:815` | 低 |
| `GetTests` | 方法 | TestExplorerService | `src\Editing\WorkbenchContribUI.cs:870` | 低 |
| `PassedCount` | 属性 | TestExplorerService | `src\Editing\WorkbenchContribUI.cs:871` | 低 |
| `NotRunCount` | 属性 | TestExplorerService | `src\Editing\WorkbenchContribUI.cs:873` | 低 |
| `GetCategories` | 方法 | SettingsService | `src\Editing\WorkbenchContribUI.cs:917` | 低 |
| `GetSetting` | 方法 | SettingsService | `src\Editing\WorkbenchContribUI.cs:918` | 低 |
| `SetSetting` | 方法 | SettingsService | `src\Editing\WorkbenchContribUI.cs:919` | 低 |
| `GetSettingValue` | 方法 | SettingsService | `src\Editing\WorkbenchContribUI.cs:920` | 低 |
| `GetByKey` | 方法 | KeybindingManager | `src\Editing\WorkbenchContribUI.cs:1016` | 低 |
| `GetByCommand` | 方法 | KeybindingManager | `src\Editing\WorkbenchContribUI.cs:1017` | 高 |
| `AddBinding` | 方法 | KeybindingManager | `src\Editing\WorkbenchContribUI.cs:1018` | 低 |
| `RemoveBinding` | 方法 | KeybindingManager | `src\Editing\WorkbenchContribUI.cs:1019` | 低 |
| `GenerateKeybindingsJson` | 方法 | KeybindingManager | `src\Editing\WorkbenchContribUI.cs:1021` | 低 |
| `GetActiveExtensions` | 方法 | ExtensionManager | `src\Editing\WorkbenchContribUI.cs:1070` | 低 |
| `ActivateExtension` | 方法 | ExtensionManager | `src\Editing\WorkbenchContribUI.cs:1071` | 低 |
| `DeactivateExtension` | 方法 | ExtensionManager | `src\Editing\WorkbenchContribUI.cs:1072` | 低 |
| `GeneratePackageJson` | 方法 | ExtensionManager | `src\Editing\WorkbenchContribUI.cs:1086` | 低 |
| `GetLeftItems` | 方法 | StatusBarService | `src\Editing\WorkbenchContribUI.cs:1143` | 低 |
| `GetRightItems` | 方法 | StatusBarService | `src\Editing\WorkbenchContribUI.cs:1144` | 低 |
| `DismissAll` | 方法 | NotificationsService | `src\Editing\WorkbenchContribUI.cs:1182` | 低 |
| `GetActive` | 方法 | NotificationsService | `src\Editing\WorkbenchContribUI.cs:1183` | 低 |
| `AddFolder` | 方法 | MultiRootWorkspace | `src\Editing\WorkbenchContribUI.cs:1252` | 低 |
| `RemoveFolder` | 方法 | MultiRootWorkspace | `src\Editing\WorkbenchContribUI.cs:1253` | 低 |
| `SaveWorkspace` | 方法 | MultiRootWorkspace | `src\Editing\WorkbenchContribUI.cs:1256` | 低 |
| `LoadWorkspace` | 方法 | MultiRootWorkspace | `src\Editing\WorkbenchContribUI.cs:1275` | 低 |
| `GetAllFiles` | 方法 | MultiRootWorkspace | `src\Editing\WorkbenchContribUI.cs:1290` | 低 |
| `GetAllCommands` | 方法 | CommandPaletteService | `src\Editing\WorkbenchEnhanced.cs:138` | 高 |
| `SearchFilesAsync` | 方法 | QuickOpenService | `src\Editing\WorkbenchEnhanced.cs:192` | 低 |
| `SearchSymbols` | 方法 | QuickOpenService | `src\Editing\WorkbenchEnhanced.cs:239` | 低 |
| `ParseGoToLine` | 方法 | QuickOpenService | `src\Editing\WorkbenchEnhanced.cs:275` | 低 |
| `RecordFileOpen` | 方法 | QuickOpenService | `src\Editing\WorkbenchEnhanced.cs:291` | 低 |
| `GetRecentFiles` | 方法 | QuickOpenService | `src\Editing\WorkbenchEnhanced.cs:301` | 低 |
| `BackgroundColorKey` | 属性 | EnhancedStatusBarItem | `src\Editing\WorkbenchEnhanced.cs:318` | 低 |
| `ForegroundColorKey` | 属性 | EnhancedStatusBarItem | `src\Editing\WorkbenchEnhanced.cs:319` | 低 |
| `AddOrReplace` | 方法 | StatusBarEnhancedService | `src\Editing\WorkbenchEnhanced.cs:338` | 低 |
| `UpdateText` | 方法 | StatusBarEnhancedService | `src\Editing\WorkbenchEnhanced.cs:352` | 低 |
| `SetContext` | 方法 | ContextKeyService | `src\Editing\WorkbenchEnhanced.cs:381` | 低 |
| `RemoveContext` | 方法 | ContextKeyService | `src\Editing\WorkbenchEnhanced.cs:396` | 低 |
| `EvaluateWhen` | 方法 | ContextKeyService | `src\Editing\WorkbenchEnhanced.cs:399` | 低 |
| `RegisterMenuItem` | 方法 | MenuRegistry | `src\Editing\WorkbenchFramework.cs:52` | 低 |
| `UnregisterMenuItem` | 方法 | MenuRegistry | `src\Editing\WorkbenchFramework.cs:68` | 低 |
| `EditorTitleContext` | 字段 | MenuRegistry | `src\Editing\WorkbenchFramework.cs:77` | 低 |
| `MenuBarFile` | 字段 | MenuRegistry | `src\Editing\WorkbenchFramework.cs:80` | 低 |
| `MenuBarEdit` | 字段 | MenuRegistry | `src\Editing\WorkbenchFramework.cs:81` | 低 |
| `MenuBarView` | 字段 | MenuRegistry | `src\Editing\WorkbenchFramework.cs:82` | 低 |
| `MenuBarGo` | 字段 | MenuRegistry | `src\Editing\WorkbenchFramework.cs:83` | 低 |
| `MenuBarRun` | 字段 | MenuRegistry | `src\Editing\WorkbenchFramework.cs:84` | 低 |
| `MenuBarTerminal` | 字段 | MenuRegistry | `src\Editing\WorkbenchFramework.cs:85` | 低 |
| `MenuBarHelp` | 字段 | MenuRegistry | `src\Editing\WorkbenchFramework.cs:86` | 低 |
| `DefaultVisible` | 属性 | ViewContainerDescriptor | `src\Editing\WorkbenchFramework.cs:170` | 低 |
| `GetContainers` | 方法 | ViewContainerRegistry | `src\Editing\WorkbenchFramework.cs:195` | 低 |
| `GetContainer` | 方法 | ViewContainerRegistry | `src\Editing\WorkbenchFramework.cs:202` | 低 |
| `AlwaysShow` | 属性 | QuickPickItem | `src\Editing\WorkbenchFramework.cs:553` | 低 |
| `SetWorkspacePath` | 方法 | StorageService | `src\Editing\WorkbenchFramework.cs:674` | 低 |
| `SplitGroup` | 方法 | EditorLayoutManager | `src\Editing\WorkbenchFramework.cs:777` | 低 |
| `CloseGroup` | 方法 | EditorLayoutManager | `src\Editing\WorkbenchFramework.cs:785` | 低 |
| `ActivateGroup` | 方法 | EditorLayoutManager | `src\Editing\WorkbenchFramework.cs:794` | 低 |
| `GetAllGroups` | 方法 | EditorLayoutManager | `src\Editing\WorkbenchFramework.cs:800` | 低 |
| `WordWrapColumn` | 属性 | EditorOptions | `src\Editing\WorkbenchFramework.cs:858` | 低 |
| `RenderWhitespace` | 属性 | EditorOptions | `src\Editing\WorkbenchFramework.cs:861` | 低 |
| `RenderControlCharacters` | 属性 | EditorOptions | `src\Editing\WorkbenchFramework.cs:862` | 低 |
| `UnregisterCommand` | 方法 | CommandService | `src\Editing\WorkbenchServices.cs:75` | 高 |
| `HasCommand` | 方法 | CommandService | `src\Editing\WorkbenchServices.cs:102` | 高 |
| `GetAllCommands` | 方法 | CommandService | `src\Editing\WorkbenchServices.cs:105` | 高 |
| `RegisterBuiltinCommands` | 方法 | CommandService | `src\Editing\WorkbenchServices.cs:111` | 高 |
| `AnchorLine` | 属性 | ZoneWidget | `src\Editing\ZoneWidget.cs:31` | 低 |
| `Widget` | 属性 | HoverPopupController | `src\Editing\ZoneWidget.cs:283` | 低 |
| `SetProvider` | 方法 | HoverPopupController | `src\Editing\ZoneWidget.cs:294` | 低 |
| `ClassicFontName` | 字段 | FdclDefaults | `src\Fdcl\FdclDefaults.cs:19` | 低 |
| `ClassicFontSize` | 字段 | FdclDefaults | `src\Fdcl\FdclDefaults.cs:22` | 低 |
| `CategoryOf` | 方法 | FdclDefaults | `src\Fdcl\FdclDefaults.cs:68` | 低 |
| `ColorValue` | 属性 | FdclProperty | `src\Fdcl\FdclModel.cs:120` | 低 |
| `CategoryNames` | 字段 | FdclPropertyCatalog | `src\Fdcl\FdclPropertyCatalog.cs:182` | 低 |
| `IsShowing` | 属性 | FdclRuntime | `src\Fdcl\FdclRuntime.cs:38` | 低 |
| `ShowModeless` | 方法 | FdclRuntime | `src\Fdcl\FdclRuntime.cs:57` | 低 |
| `GetTileString` | 方法 | FdclRuntime | `src\Fdcl\FdclRuntime.cs:352` | 低 |
| `GetTileBool` | 方法 | FdclRuntime | `src\Fdcl\FdclRuntime.cs:359` | 低 |
| `GetTileDouble` | 方法 | FdclRuntime | `src\Fdcl\FdclRuntime.cs:365` | 低 |
| `SetTileEnabled` | 方法 | FdclRuntime | `src\Fdcl\FdclRuntime.cs:423` | 低 |
| `SetTileVisible` | 方法 | FdclRuntime | `src\Fdcl\FdclRuntime.cs:430` | 低 |
| `CurrentName` | 属性 | FdclSharedTheme | `src\Fdcl\FdclSharedTheme.cs:27` | 低 |
| `IsRepository` | 方法 | GitService | `src\Features\GitService.cs:238` | 低 |
| `RaisedCount` | 属性 | CadErrorCenter | `src\Lisp\CadErrorCenter.cs:151` | 低 |
| `InvalidateGrammars` | 方法 | VsCodeExtensionHost | `src\Plugins\VsCodeExtensionHost.cs:979` | 低 |
| `Canonical` | 方法 | PathUtil | `src\Project\PathUtil.cs:100` | 低 |
| `NeedsHost` | 属性 | ProjectTargetInfo | `src\Project\ProjectTargetInfo.cs:97` | 低 |
| `AutoDetectInstalledAutoCAD` | 方法 | ToolchainDiscoveryService | `src\Project\ProjectToolchainService.cs:463` | 低 |
| `BuildArxCompileCommand` | 方法 | ToolchainDiscoveryService | `src\Project\ProjectToolchainService.cs:607` | 高 |
| `BatchBuildForMultipleCadVersions` | 方法 | ToolchainDiscoveryService | `src\Project\ProjectToolchainService.cs:646` | 低 |
| `GetVcVarsEnvironment` | 方法 | ToolchainDiscoveryService | `src\Project\ProjectToolchainService.cs:716` | 低 |
| `GenerateNxOpenCsproj` | 方法 | ToolchainDiscoveryService | `src\Project\ProjectToolchainService.cs:756` | 低 |
| `GenerateArxVcxproj` | 方法 | ToolchainDiscoveryService | `src\Project\ProjectToolchainService.cs:790` | 低 |
| `GenerateArxEntryPoint` | 方法 | ToolchainDiscoveryService | `src\Project\ProjectToolchainService.cs:843` | 低 |
| `GenerateNxOpenEntryPoint` | 方法 | ToolchainDiscoveryService | `src\Project\ProjectToolchainService.cs:883` | 低 |
| `CompletedAt` | 属性 | BatchBuildResult | `src\Project\ProjectToolchainService.cs:935` | 低 |
| `DescribeWorkspace` | 方法 | SingleFileRunner | `src\Project\SingleFileRunner.cs:64` | 低 |
| `BuildAsync` | 方法 | VlForgeService | `src\Project\VlForgeService.cs:367` | 低 |
| `CompileSingleFile` | 方法 | VlForgeService | `src\Project\VlForgeService.cs:375` | 低 |
| `BuildProject` | 方法 | VlForgeService | `src\Project\VlForgeService.cs:416` | 低 |
| `BuildApplication` | 方法 | VlForgeService | `src\Project\VlForgeService.cs:431` | 低 |
| `GetVersion` | 方法 | VlForgeService | `src\Project\VlForgeService.cs:552` | 低 |
| `GetShellInitScript` | 方法 | VlForgeService | `src\Project\VlForgeService.cs:584` | 低 |
| `Ratio` | 属性 | LispPackResult | `src\Security\LispPacker.cs:33` | 低 |
| `SuccessKey` | 字段 | IdeTheme | `src\Themes\IdeTheme.cs:26` | 低 |
| `ErrorKey` | 字段 | IdeTheme | `src\Themes\IdeTheme.cs:27` | 低 |
| `WarningKey` | 字段 | IdeTheme | `src\Themes\IdeTheme.cs:28` | 低 |
| `DimForegroundKey` | 字段 | IdeThemeStyles | `src\Themes\IdeThemeStyles.cs:30` | 低 |
| `GetButtons` | 方法 | ActivityBarControl | `src\Views\ActivityBarControl.cs:270` | 低 |
| `UpdateTree` | 方法 | ProjectTreePane | `src\Views\BuiltinPanes.cs:47` | 低 |
| `UpdateOutline` | 方法 | OutlinePane | `src\Views\BuiltinPanes.cs:83` | 低 |
| `RefreshContent` | 方法 | DebugPane | `src\Views\BuiltinPanes.cs:160` | 低 |
| `RefreshContent` | 方法 | AiPane | `src\Views\BuiltinPanes.cs:200` | 低 |
| `GetSchema` | 方法 | ConfigurationService | `src\Views\ConfigurationService.cs:76` | 低 |
| `LoadValues` | 方法 | ConfigurationService | `src\Views\ConfigurationService.cs:132` | 低 |
| `EnumLabels` | 属性 | ConfigurationSchema | `src\Views\ConfigurationService.cs:163` | 低 |
| `AppendSeparator` | 方法 | MenuRegistry | `src\Views\MenuRegistry.cs:140` | 低 |
| `GetKeyValue` | 方法 | IContextKeyService | `src\Views\MenuRegistry.cs:209` | 低 |
| `SidebarVisible` | 字段 | WorkbenchContext | `src\Views\MenuRegistry.cs:310` | 低 |
| `PanelVisible` | 字段 | WorkbenchContext | `src\Views\MenuRegistry.cs:311` | 低 |
| `SingleInstance` | 属性 | PanelDescriptor | `src\Views\PanelPartControl.cs:53` | 低 |
| `DeregisterPanel` | 方法 | PanelRegistry | `src\Views\PanelPartControl.cs:79` | 低 |
| `IsPanelVisible` | 属性 | PanelPartControl | `src\Views\PanelPartControl.cs:127` | 低 |
| `ShowPanel` | 方法 | PanelPartControl | `src\Views\PanelPartControl.cs:198` | 低 |
| `OnCancel` | 属性 | ProgressTask | `src\Views\ProgressService.cs:37` | 低 |
| `StartProgress` | 方法 | ProgressService | `src\Views\ProgressService.cs:75` | 低 |
| `ReportProgress` | 方法 | ProgressService | `src\Views\ProgressService.cs:104` | 低 |
| `CompleteProgress` | 方法 | ProgressService | `src\Views\ProgressService.cs:123` | 低 |
| `SetNumberBadge` | 方法 | ProgressService | `src\Views\ProgressService.cs:147` | 低 |
| `SetIconBadge` | 方法 | ProgressService | `src\Views\ProgressService.cs:163` | 低 |
| `GetBadge` | 方法 | ProgressService | `src\Views\ProgressService.cs:182` | 低 |
| `GetActiveTasks` | 方法 | ProgressService | `src\Views\ProgressService.cs:190` | 低 |
| `SetProgress` | 方法 | ProgressIndicator | `src\Views\ProgressService.cs:240` | 低 |
| `AddTitleAction` | 方法 | SidebarPart | `src\Views\SidebarPart.cs:204` | 低 |
| `BackgroundColorKey` | 属性 | StatusBarEntry | `src\Views\StatusBarService.cs:62` | 低 |
| `ForegroundColorKey` | 属性 | StatusBarEntry | `src\Views\StatusBarService.cs:65` | 低 |
| `OnDidChangeContainer` | 事件 | ViewDescriptorService | `src\Views\ViewDescriptorService.cs:35` | 低 |
| `ToggleViewVisibility` | 方法 | ViewDescriptorService | `src\Views\ViewDescriptorService.cs:79` | 低 |
| `GetVisibleViewIds` | 方法 | ViewDescriptorService | `src\Views\ViewDescriptorService.cs:107` | 低 |
| `GetContainer` | 方法 | ViewDescriptorService | `src\Views\ViewDescriptorService.cs:136` | 低 |
| `GetViewLocation` | 方法 | ViewDescriptorService | `src\Views\ViewDescriptorService.cs:150` | 低 |
| `SetTitleDescription` | 方法 | ViewPane | `src\Views\ViewPane.cs:307` | 低 |
| `SetAllVisible` | 方法 | ViewPaneContainer | `src\Views\ViewPaneContainer.cs:119` | 低 |
| `LayoutPanes` | 方法 | ViewPaneContainer | `src\Views\ViewPaneContainer.cs:130` | 低 |
| `ViewProject` | 字段 | WorkbenchLayout | `src\Views\WorkbenchLayout.cs:47` | 低 |
| `ViewOutline` | 字段 | WorkbenchLayout | `src\Views\WorkbenchLayout.cs:48` | 低 |
| `IsInitialized` | 属性 | WorkbenchServices | `src\Views\WorkbenchServices.cs:38` | 低 |
| `SetStatusMessage` | 方法 | WorkbenchServices | `src\Views\WorkbenchServices.cs:114` | 低 |
| `SetProjectName` | 方法 | WorkbenchServices | `src\Views\WorkbenchServices.cs:124` | 低 |
| `SetCadStatus` | 方法 | WorkbenchServices | `src\Views\WorkbenchServices.cs:134` | 低 |
| `SetCursorPosition` | 方法 | WorkbenchServices | `src\Views\WorkbenchServices.cs:144` | 低 |
| `SetLanguage` | 方法 | WorkbenchServices | `src\Views\WorkbenchServices.cs:155` | 低 |
| `SetEncoding` | 方法 | WorkbenchServices | `src\Views\WorkbenchServices.cs:166` | 低 |
| `StorageId` | 属性 | ViewContainerDescriptor | `src\Views\WorkbenchViews.cs:56` | 低 |
| `HideIfEmpty` | 属性 | ViewContainerDescriptor | `src\Views\WorkbenchViews.cs:62` | 低 |
| `RegisterView` | 方法 | ViewsRegistry | `src\Views\WorkbenchViews.cs:204` | 低 |
| `DeregisterView` | 方法 | ViewsRegistry | `src\Views\WorkbenchViews.cs:225` | 低 |

## 六、只有字符串/XAML/资源引用（111，删除前先确认不是按名反射）

| 成员 | 种类 | 位置 | 命中来源 |
| --- | --- | --- | --- |
| `Terminate` | 方法 | `FreeDebugger\src\AutoCAD\LispDebuggerCommands.cs:35` | 字符串 |
| `LispRuntimeErrorReporter` | 类型 | `FreeDebugger\src\AutoCAD\LispRuntimeErrorReporter.cs:13` | 类型内有 [LispFunction]/[CommandMethod] 等按名入口 |
| `Root` | 属性 | `FreeDebugger\src\AutoCAD\LispScriptRunner.cs:199` | 字符串 + 资源/脚本 |
| `TopLevelFormCount` | 属性 | `FreeDebugger\src\Core\Models.cs:130` | 资源/脚本 |
| `FdclDclApi` | 类型 | `FreeFdclRuntime\src\AutoCAD\FdclDclApi.cs:36` | 资源/脚本 + 类型内有 [LispFunction]/[CommandMethod] 等按名入口 |
| `Terminate` | 方法 | `FreeFdclRuntime\src\AutoCAD\FdclExtension.cs:91` | 字符串 |
| `FdclUiApi` | 类型 | `FreeFdclRuntime\src\AutoCAD\FdclUiApi.cs:33` | 类型内有 [LispFunction]/[CommandMethod] 等按名入口 |
| `Attachments` | 属性 | `src\Ai\LanguageModelService.cs:250` | 字符串 + 资源/脚本 |
| `TopLevelFormCount` | 属性 | `src\Core\Models.cs:130` | 资源/脚本 |
| `Events` | 属性 | `src\Core\VlrEventCatalog.cs:30` | 资源/脚本 |
| `StackList_SelectionChanged` | 方法 | `src\Debug\CSharpDebugWindow.xaml.cs:137` | XAML |
| `HighContrast` | 属性 | `src\Editing\AccessibilityI18nEnhanced.cs:234` | 字符串 |
| `ZoomExtents` | 方法 | `src\Editing\AutoCADContrib.cs:237` | 资源/脚本 |
| `Regen` | 方法 | `src\Editing\AutoCADContrib.cs:238` | 资源/脚本 |
| `AcadVersion` | 属性 | `src\Editing\AutoCADContrib.cs:303` | 字符串 |
| `LineWeight` | 属性 | `src\Editing\AutoCADContrib.cs:433` | 资源/脚本 |
| `GetBlock` | 方法 | `src\Editing\AutoCADContrib.cs:469` | 字符串 |
| `XAxis` | 属性 | `src\Editing\AutoCADContrib.cs:478` | 资源/脚本 |
| `YAxis` | 属性 | `src\Editing\AutoCADContrib.cs:478` | 资源/脚本 |
| `ArcLength` | 方法 | `src\Editing\AutoCADContrib.cs:507` | 资源/脚本 |
| `Centroid` | 方法 | `src\Editing\AutoCADContrib.cs:512` | 资源/脚本 |
| `ObliqueAngle` | 属性 | `src\Editing\AutoCADContrib.cs:570` | 资源/脚本 |
| `Copies` | 属性 | `src\Editing\AutoCADContrib.cs:694` | 资源/脚本 |
| `OutputFile` | 属性 | `src\Editing\AutoCADContrib.cs:694` | 字符串 |
| `CenterX` | 属性 | `src\Editing\AutoCADContrib.cs:709` | 资源/脚本 |
| `CenterY` | 属性 | `src\Editing\AutoCADContrib.cs:709` | 资源/脚本 |
| `Lineweight` | 属性 | `src\Editing\AutoCADContrib.cs:735` | 资源/脚本 |
| `CreateLine` | 方法 | `src\Editing\AutoCADContrib.cs:738` | 字符串 |
| `CreateCircle` | 方法 | `src\Editing\AutoCADContrib.cs:739` | 字符串 |
| `CreateArc` | 方法 | `src\Editing\AutoCADContrib.cs:740` | 字符串 |
| `Restore` | 方法 | `src\Editing\CSharpLanguageService.cs:1005` | 资源/脚本 |
| `Test` | 方法 | `src\Editing\CSharpLanguageService.cs:1027` | 字符串 + 资源/脚本 |
| `Unregister` | 方法 | `src\Editing\DebugContrib.cs:646` | 资源/脚本 |
| `GetSession` | 方法 | `src\Editing\DebugContrib.cs:935` | 字符串 |
| `SetVariable` | 方法 | `src\Editing\DebugEnhanced.cs:262` | 资源/脚本 |
| `Address` | 属性 | `src\Editing\DebugModelService.cs:525` | 字符串 |
| `InstructionText` | 属性 | `src\Editing\DebugModelService.cs:525` | 字符串 |
| `AddRegion` | 方法 | `src\Editing\DebugModelService.cs:568` | 资源/脚本 |
| `Session` | 属性 | `src\Editing\DebugModelService.cs:718` | 字符串 |
| `GetColor` | 方法 | `src\Editing\DebugService.cs:793` | 资源/脚本 |
| `ApplyTheme` | 方法 | `src\Editing\DesignerContrib.cs:400` | 字符串 |
| `Zoom` | 属性 | `src\Editing\DesignerContrib.cs:637` | 字符串 + 资源/脚本 |
| `Export` | 方法 | `src\Editing\DesignerContrib.cs:677` | 字符串 + 资源/脚本 |
| `ShowAll` | 方法 | `src\Editing\DesignerTools.cs:931` | 资源/脚本 |
| `CurrentStep` | 属性 | `src\Editing\DesignerTools.cs:1082` | 资源/脚本 |
| `Events` | 属性 | `src\Editing\DesignerTools.cs:1095` | 资源/脚本 |
| `GetResource` | 方法 | `src\Editing\DesignerTools.cs:1229` | 资源/脚本 |
| `Volume` | 属性 | `src\Editing\EditorFeaturesMain.cs:1265` | 资源/脚本 |
| `Resize` | 方法 | `src\Editing\EditorWorkbenchServices.cs:258` | 字符串 + 资源/脚本 |
| `FormatError` | 方法 | `src\Editing\ExtensionsContrib.cs:582` | 资源/脚本 |
| `Enable` | 方法 | `src\Editing\ExtensionsContrib.cs:632` | 字符串 + 资源/脚本 |
| `Disable` | 方法 | `src\Editing\ExtensionsContrib.cs:633` | 资源/脚本 |
| `GetTheme` | 方法 | `src\Editing\ExtensionsContrib.cs:966` | 资源/脚本 |
| `Menus` | 属性 | `src\Editing\ExtensionSystemEnhanced.cs:65` | 资源/脚本 |
| `Creates` | 属性 | `src\Editing\LanguageProviders.cs:812` | 资源/脚本 |
| `Deletes` | 属性 | `src\Editing\LanguageProviders.cs:813` | 资源/脚本 |
| `Renames` | 属性 | `src\Editing\LanguageProviders.cs:814` | 资源/脚本 |
| `Distance` | 方法 | `src\Editing\NxOpenContrib.cs:212` | 字符串 + 资源/脚本 |
| `ConstraintType` | 属性 | `src\Editing\NxOpenContrib.cs:243` | 字符串 |
| `AddLine` | 方法 | `src\Editing\NxOpenContrib.cs:251` | 资源/脚本 |
| `AddCircle` | 方法 | `src\Editing\NxOpenContrib.cs:252` | 资源/脚本 |
| `AddArc` | 方法 | `src\Editing\NxOpenContrib.cs:253` | 资源/脚本 |
| `AddComponent` | 方法 | `src\Editing\NxOpenContrib.cs:302` | 字符串 |
| `AddView` | 方法 | `src\Editing\NxOpenContrib.cs:321` | 字符串 |
| `AddConstraint` | 方法 | `src\Editing\NxOpenContrib.cs:341` | 字符串 |
| `Bodies` | 属性 | `src\Editing\NxOpenContrib.cs:423` | 资源/脚本 |
| `Axis` | 属性 | `src\Editing\NxOpenContrib.cs:424` | 资源/脚本 |
| `Direction` | 属性 | `src\Editing\NxOpenContrib.cs:445` | 资源/脚本 |
| `Export` | 方法 | `src\Editing\NxOpenContrib.cs:484` | 字符串 + 资源/脚本 |
| `Components` | 属性 | `src\Editing\NxOpenContrib.cs:492` | 资源/脚本 |
| `Lower` | 属性 | `src\Editing\NxOpenContrib.cs:544` | 资源/脚本 |
| `Datum` | 属性 | `src\Editing\NxOpenContrib.cs:544` | 字符串 |
| `AddTolerance` | 方法 | `src\Editing\NxOpenContrib.cs:552` | 资源/脚本 |
| `GetTotalLength` | 方法 | `src\Editing\NxOpenContrib.cs:624` | 资源/脚本 |
| `Enable` | 方法 | `src\Editing\ProblemsContrib.cs:515` | 字符串 + 资源/脚本 |
| `Disable` | 方法 | `src\Editing\ProblemsContrib.cs:516` | 资源/脚本 |
| `Events` | 属性 | `src\Editing\TerminalEnhanced.cs:100` | 资源/脚本 |
| `DeleteProfile` | 方法 | `src\Editing\TerminalTestContrib.cs:289` | 资源/脚本 |
| `GetDistance` | 方法 | `src\Editing\WordPartOperations.cs:145` | 资源/脚本 |
| `Lock` | 方法 | `src\Editing\WorkbenchContribAdmin.cs:711` | 资源/脚本 |
| `GetSize` | 方法 | `src\Editing\WorkbenchContribAdvanced.cs:1003` | 字符串 + 资源/脚本 |
| `SetTitle` | 方法 | `src\Editing\WorkbenchContribAdvanced.cs:1137` | 字符串 |
| `EditorTitle` | 字段 | `src\Editing\WorkbenchFramework.cs:76` | 字符串 |
| `ExplorerContext` | 字段 | `src\Editing\WorkbenchFramework.cs:78` | 字符串 |
| `AddButton` | 方法 | `src\Editing\WorkbenchFramework.cs:227` | 字符串 + 资源/脚本 |
| `Unregister` | 方法 | `src\Editing\WorkbenchFramework.cs:355` | 资源/脚本 |
| `Base` | 属性 | `src\Editing\WorkbenchFramework.cs:385` | 资源/脚本 |
| `SetColor` | 方法 | `src\Fdcl\FdclColorPreviewBox.cs:227` | 资源/脚本 |
| `RefResults_MouseDoubleClick` | 方法 | `src\UI\Wpf\MainWindow.Features.cs:1245` | XAML |
| `WatchList_MouseDoubleClick` | 方法 | `src\UI\Wpf\MainWindow.Features.cs:1872` | XAML |
| `OutlineList_MouseDoubleClick` | 方法 | `src\UI\Wpf\MainWindow.Features.cs:1917` | XAML |
| `OutlineList_KeyDown` | 方法 | `src\UI\Wpf\MainWindow.Features.cs:1922` | XAML |
| `RuntimeErrorList_MouseDoubleClick` | 方法 | `src\UI\Wpf\MainWindow.xaml.cs:4681` | XAML |
| `BuildOutput_MouseDoubleClick` | 方法 | `src\UI\Wpf\MainWindow.xaml.cs:4980` | XAML |
| `RunOutput_MouseDoubleClick` | 方法 | `src\UI\Wpf\MainWindow.xaml.cs:4998` | XAML |
| `EditorTitle` | 字段 | `src\Views\MenuRegistry.cs:33` | 字符串 |
| `ViewTitle` | 字段 | `src\Views\MenuRegistry.cs:35` | 字符串 |
| `ViewTitleContext` | 字段 | `src\Views\MenuRegistry.cs:37` | 字符串 |
| `ViewContainerTitle` | 字段 | `src\Views\MenuRegistry.cs:39` | 字符串 |
| `ActivityBarContext` | 字段 | `src\Views\MenuRegistry.cs:41` | 字符串 |
| `ExplorerContext` | 字段 | `src\Views\MenuRegistry.cs:43` | 字符串 |
| `StatusBarMenu` | 字段 | `src\Views\MenuRegistry.cs:45` | 字符串 |
| `PanelTitle` | 字段 | `src\Views\MenuRegistry.cs:47` | 字符串 |
| `MenubarFile` | 字段 | `src\Views\MenuRegistry.cs:49` | 字符串 |
| `MenubarEdit` | 字段 | `src\Views\MenuRegistry.cs:51` | 字符串 |
| `MenubarView` | 字段 | `src\Views\MenuRegistry.cs:53` | 字符串 |
| `MenubarTools` | 字段 | `src\Views\MenuRegistry.cs:55` | 字符串 |
| `GlobalActivity` | 字段 | `src\Views\MenuRegistry.cs:57` | 字符串 |
| `SetTitle` | 方法 | `src\Views\SidebarPart.cs:225` | 字符串 |
| `RemoveEntry` | 方法 | `src\Views\StatusBarService.cs:117` | 资源/脚本 |
| `SetTitle` | 方法 | `src\Views\ViewPane.cs:320` | 字符串 |

## 七、死代码热点文件（前 20，按孤立条目数排序）

| 文件 | 孤立合计 | 孤立类型 | 孤立成员 | 文件行数 |
| --- | --- | --- | --- | --- |
| `src\Editing\NxOpenContrib.cs` | 121 | 4 | 117 | 629 |
| `src\Editing\AutoCADContrib.cs` | 85 | 1 | 84 | 754 |
| `src\Editing\DesignerTools.cs` | 61 | 1 | 60 | 1658 |
| `src\Editing\DebugModelService.cs` | 54 | 10 | 44 | 910 |
| `src\Editing\AiServices.cs` | 53 | 15 | 38 | 617 |
| `src\Editing\WorkbenchContribUI.cs` | 51 | 2 | 49 | 1310 |
| `src\Editing\WorkbenchContribAdvanced.cs` | 49 | 9 | 40 | 1162 |
| `src\Editing\ProblemsContrib.cs` | 48 | 5 | 43 | 1189 |
| `src\Editing\EditorWorkbenchServices.cs` | 47 | 0 | 47 | 1751 |
| `src\Editing\DebugService.cs` | 46 | 7 | 39 | 795 |
| `src\Editing\ExtensionsContrib.cs` | 44 | 4 | 40 | 1073 |
| `src\Editing\EditorFeaturesMisc.cs` | 40 | 1 | 39 | 1186 |
| `src\Editing\EditorFeaturesMain.cs` | 39 | 22 | 17 | 1989 |
| `src\Editing\DebugContrib.cs` | 35 | 10 | 25 | 1161 |
| `src\Editing\TerminalTestContrib.cs` | 33 | 3 | 30 | 345 |
| `src\Editing\ScmService.cs` | 32 | 1 | 31 | 1268 |
| `src\Editing\CSharpLanguageService.cs` | 30 | 7 | 23 | 1211 |
| `src\Editing\EditorFeaturesLanguage.cs` | 30 | 15 | 15 | 1290 |
| `src\Editing\DesignerContrib.cs` | 29 | 1 | 28 | 681 |
| `src\Editing\WorkbenchFramework.cs` | 28 | 6 | 22 | 864 |

## 八、复跑

```
dotnet build tools\deadcode-scan\DeadCodeScan.csproj -c Release
.\tools\deadcode-scan\bin\Release\net10.0\DeadCodeScan.exe . --out docs\DEADCODE-YYYY-MM-DD.md
```

扫描器只读源码，不改任何文件；结论要落到"删"之前，建议对可疑项先跑一次 `--selftest` / `--uiaudit` 确认没有按名字调用的地方。

