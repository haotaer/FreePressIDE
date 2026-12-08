# IDE 自检程序（ide-selftest）

自动验证 FreePressIDE 各功能是否真的可用，而不是"编译通过 / 点了没崩"。

## 运行

```powershell
cd D:\FreePress\C#.netFreePressIDE\tools\ide-selftest
dotnet run -c Release
```

- 末行 `RESULT: PASS    通过 N / 失败 0 / 跳过 0`，退出码 0 = 全过。
- 失败项会直接在末行下面逐条列出，含实际值，便于定位。
- 会输出 `out.txt` / `err.txt`（重定向用），控制台输出每次都 flush，卡住也能看到卡在哪一步。

## 三个阶段

1. **静态菜单接线检查**
   正则扫 `src\UI\Wpf\MainWindow.xaml` 里所有 `x:Name="mi*"`，再到 `MainWindow.xaml.cs` + `MainWindow.Features.cs` + `MainWindow.ActivityBar.cs` 三个部分类的拼接文本里找引用。
   任何一项没出现在代码里就 FAIL（白名单仅 `miCadMenu`）。
   这一层专门防"菜单项存在但点了没反应"——之前 `CurrentEditor()` 永远返回 null，125 个菜单大半静默失效，就是这样漏掉的。

2. **CodeEditor 运行时功能**
   真实 `new CodeEditor()`，不依赖窗口：载入文本、撤销/重做、删括号后自动出 LSP003、诊断写入 `DiagnosticCollection`、折叠、括号匹配、查找面板、缩放、语法高亮、粘贴近乎 20 项，外加 20+ 编辑器方法的 `Smoke`（不抛异常即 PASS）。

3. **主窗口与当前编辑器（窗口级）**
   - `new FreePressIde.App()` + `InitializeComponent()` 先装 App.xaml 资源，否则 `StaticResourceExtension` 会抛 XamlParseException。
   - 反射调 `AddEditorTab` 开标签、切 `editorTabs.SelectedIndex`、调 `CurrentEditor()`，断言拿到同一实例。
   - 对 21 个"不弹对话框、不启动进程"的菜单项触发 `Click`，再补语义断言：复制行 +1 行、删除行 −1 行、放大字号变大、重置回 100%、自动换行翻转、撤销/重做文本还原、折叠全部产生 `FoldingMargin`。

## 已知边界

- 会弹窗、起进程、连 CAD/Git/AI 的菜单项不自动点击（`miBuild`、`miRun`、`miGit*`、`miAi*`、`miCad*` 等），需要人工或用专门的集成测试。
- 快捷键路径（`MainWindow_PreviewKeyDown`）目前未覆盖。
- 断言"某菜单点击后状态变化"依赖 `Click` 辅助方法先翻转 `IsChecked` 再 `RaiseEvent`：真实鼠标点击由 `ButtonBase.OnClick` 完成翻转，直接 `RaiseEvent(ClickEvent)` 会跳过它。

## 扩展方式

- 加菜单语义断言：在 `MainWindowTests()` 里 `Click(items, "miXxx")` 后断言编辑器或设置的实际状态。
- 加编辑器能力：在 `RuntimeEditorTests()` 里用 `Check(label, 条件, 失败时打印的值)`，不要只写 `Smoke`。
- 新增阶段：仿照现有 `Phase(...)` + 计数即可。

## 配套回归

```powershell
cd D:\FreePress\C#.netFreePressIDE\tools\odcl-ide-check
dotnet run -c Release      # 末行必须是 RESULT: PASS
```

改完源码后顺序：`dotnet build FreePressIDE.csproj -c Release` → 两个回归 → `.\BuildAndCopy.ps1 -Mode 2 -NoPause` 部署到 `D:\FreePressIDE`。
