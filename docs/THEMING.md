# 主题与界面偏好

这份文档说明 FreePress IDE 的主题是怎么生效的、给窗口套主题时该写什么、
以及为什么有几个控件必须"换模板"而不是"改颜色"。

---

## 1. 两套主题来自哪里

`ThemeManager` 内建两套 VS Code 主题：

| 名称 | 说明 |
|---|---|
| `Dark+ (内置)` | 对应 VS Code 的 Dark+ |
| `Light+ (内置)` | 对应 VS Code 的 Light+ |

另外可以通过 `视图 → 主题 → 从 VS Code 主题文件导入…` 载入任意
`*.json` / `*.jsonc` / `*.tmTheme`，导入后同样出现在主题列表里。

主题的选择记在 `%USERPROFILE%\.freepress\ide.json` 的 `theme` 字段，
**重启后自动恢复**（见第 5 节）。

---

## 2. 资源键（改颜色只认这些）

### 2.0 谁负责铺色：`IdePalette` + `IdeThemeStyles`

以前是 `ThemeManager.ApplyWindow()` 每次切主题把资源**重写一遍**，而且只写窗口资源。
问题是"重写"只对当时已存在的控件有效：运行时 new 出来的、以及 `InitializeComponent`
时就把 Style 解析完的控件（调试面板的局部变量/调用栈就是）永远拿不到新颜色，
于是深色主题里总会冒出几块白的。

现在分两层，**都只装一次，颜色全是 DynamicResource**：

| 层 | 文件 | 职责 |
|---|---|---|
| 画刷单例 | `src/Themes/IdePalette.cs` | 应用级资源 + `SystemColors.*` 覆盖，所有 `Ide…Brush` 键指向同一批 `SolidColorBrush` 实例；切主题只改这些实例的 `Color`，控件自动跟随 |
| 隐式样式 | `src/Themes/IdeThemeStyles.cs` | 按控件类型（TextBox / ComboBox / Button / Menu / TabItem / ListBox / DataGrid / ScrollBar…）装到 **Application.Resources**，兜住"没人手工刷"的控件 |

两条必须记住的规则：

1. 隐式样式必须装在 `Application.Resources`。控件是在 `InitializeComponent` 里解析 Style 的，
   窗口构造函数之后再往 `window.Resources` 写，对这些控件无效。
2. 写 `Style="{x:Null}"` 会同时废掉隐式样式。主窗口的 `<Menu>` 以前就是这么写的，
   结果菜单栏一直是 `#F0F0F0` 的浅灰底 —— 深色主题下一整条白。显式 `Style="{x:Null}"`
   时必须自己把 `Background` / `Foreground` 刷上。

`SystemColors.*Key` 的覆盖是必要的：WPF 原生模板（未激活的树选中、右键菜单、滚动条）
里写的是 `StaticResource {x:Static SystemColors.…BrushKey}`，只改自己的键管不到它们。

### 2.1 自有键

`ThemeManager.ApplyWindow()` 每次切换主题都会重写这些 `DynamicResource`：

### 自有键（推荐新代码使用）

| 键 | 用途 |
|---|---|
| `IdeBackgroundBrush` | 窗口 / 编辑器内容区底色 |
| `IdePanelBrush` | 侧边栏、面板、工具栏底色 |
| `IdePanelTextBrush` | 面板上的文字（比前景色略柔） |
| `IdeSectionBrush` | 分区标题、表头、略浅一档的块 |
| `IdeForegroundBrush` | 正文文字 |
| `IdeBorderBrush` | 分隔线、输入框边框 |
| `IdeAccentBrush` | 强调色（选中、下划线、主按钮） |
| `IdeSuccessBrush` / `IdeErrorBrush` / `IdeWarningBrush` | 语义色 |

### 兼容键（HandyControl / 旧代码在用）

`RegionBrush`、`SecondaryRegionBrush`、`ThirdlyRegionBrush`、`BackgroundBrush`、
`BorderBrush`、`SecondaryBorderBrush`、`PrimaryTextBrush`、`SecondaryTextBrush`、
`ThirdlyTextBrush`、`ReverseTextBrush`、`SelectedBrush`、`SelectionBrush`、`HighlightBrush`。

---

## 3. 给窗口套主题：用 `IdeTheme`

`src/Themes/IdeTheme.cs` 是统一门面。所有方法内部都是
`SetResourceReference(property, key)`，所以**切主题时颜色会自动跟着变**，
不需要重新调用。

```csharp
// 二级窗口（Git / AI / DCL / XAML / 对话框…）固定写法
public MyWindow()
{
    InitializeComponent();      // XAML 窗口：先建控件
    IdeTheme.Apply(this);       // 记住窗口主题状态
    IdeTheme.Whole(this);       // 底色 + 前景一起套
}
```

常用方法：

| 方法 | 作用 |
|---|---|
| `IsDark` | 当前是否深色 |
| `Apply(Window)` | 绑定窗口的 `Background` / `Foreground` |
| `Whole(Window)` | `Apply` + 递归把面板底色刷一遍 |
| `Back(Control)` | 控件底色 → `IdeBackgroundBrush` |
| `FillPanel(Control/Panel/Border)` | 面板底色 → `IdePanelBrush` |
| `Section(Control/TextBlock/Border)` | 分区标题底色/文字 |
| `Fore` / `ForeDim` | 正文 / 次要文字 |
| `Outline(Control)` | 边框 → `IdeBorderBrush` |
| `Input(Control)` | 输入框：底色 + 边框 + 文字 |
| `List(Control)` | 列表：底色 + 边框 + 前景 |
| `Bind(element, property, key)` | 任意属性绑任意键 |

### 不要写死颜色

```csharp
// 错：切主题不会变，深色下可能变成白底黑字或看不清
panel.Background = Brushes.White;
label.Foreground = new SolidColorBrush(Color.FromRgb(0x33, 0x33, 0x33));

// 对
IdeTheme.FillPanel(panel);
IdeTheme.ForeDim(label);
```

XAML 里同理，一律 `{DynamicResource IdePanelBrush}`，不要 `#FFFFFF`。

### 例外：设计画布保持白色

DCL 预览的画布、XAML 设计器的设计面是**模拟 CAD 对话框 / WPF 设计面**，
必须保持白色 —— 那里是"被设计的对象"，不是 IDE 的界面。只有外层容器跟主题。

---

## 4. 为什么 TabItem / ListBoxItem 必须换模板

这是踩过的坑，写清楚免得再犯：

**只改 `Background` 不生效。** WPF 内置的 Aero2 主题里，
`TabItem.Selected` 的背景在 `ControlTemplate` 内部写死成系统白，
`ListBoxItem` 的选中色也被 HandyControl 的模板写死。
外部 setter 打不过模板里的硬编码。

**正确做法：换掉模板。**

- `App.xaml` 里的 `IdeFlatTabItem`：模板只吃 `TemplateBinding Background`，
  颜色全部由外部/触发器给，杜绝模板内硬编码。
- `App.xaml` 里的 `IdeFlatListItem`：同上。

**另一个坑：`Style="{x:Null}"`。**

主界面有三个 `TabControl` 和一个 `TreeView` 写了 `Style="{x:Null}"`
（为了躲开 HandyControl 的模板嵌入），结果退回 WPF 经典模板，
深色下选中项就是白底黑字。现在这些控件显式挂
`ItemContainerStyle="{StaticResource IdeFlatTabItem}"`。

**第三个坑：ListBox 的隐式样式不参与。**

HandyControl 的 `ListBox` 样式**显式指定了 `ItemContainerStyle`**，
所以 `Application.Resources` 里给 `typeof(ListBoxItem)` 加的隐式样式根本不生效。
必须逐个挂：

```csharp
foreach (ListBox list in FindLogical<ListBox>(window))
{
    list.ItemContainerStyle = listItem;   // 这一行才是真修复
}
```

**第四个坑：窗口未渲染时 `VisualTreeHelper` 看不到内容。**

`TabItem` / `ContentControl` 的子内容在测量布局之前不在视觉树里。
用 `LogicalTreeHelper` 遍历（`ThemeManager.FindLogical<T>` 已封装）。

**第五个坑：列表框失去焦点后选中行变白。**

WPF 原生 `ListBoxItem` 模板在 `Selector.IsSelectionActive == false` 时切到
`SystemColors.InactiveSelectionHighlightBrush`（浅灰白）。两个地方一起治：

1. `IdePalette` 把 `InactiveSelectionHighlightBrushKey` 覆盖成 `AccentMuted`；
2. `App.xaml` 的 `IdeFlatListItem` 里用 MultiTrigger 显式接管：

```xml
<MultiTrigger>
  <MultiTrigger.Conditions>
    <Condition Property="IsSelected" Value="True"/>
    <Condition Property="Selector.IsSelectionActive" Value="False"/>
  </MultiTrigger.Conditions>
  <Setter Property="Background" Value="{DynamicResource IdeAccentMutedBrush}"/>
  <Setter Property="Foreground" Value="{DynamicResource IdeOnAccentBrush}"/>
</MultiTrigger>
```

注意条件属性是 `Selector.IsSelectionActive`，不是 `IsSelectionActive`（后者在
`ListBoxItem` 上不存在，XAML 会直接编译报错）。
回归入口：`--windowshot aidiscovery --blur`（把焦点交给一个 1×1 透明窗口后再截）。

---

## 5. 界面偏好持久化

`src/UI/Wpf/IdeSettings.cs`，存 `%USERPROFILE%\.freepress\ide.json`：

```json
{
  "theme": "Dark+ (内置)",
  "extensionGrammar": false,
  "breakOnError": false,
  "leftPanelTab": 0,
  "bottomPanelTab": 0,
  "wordWrap": true,
  "fontSize": 14,
  "recentFiles": ["D:\\FreePress\\APP\\Free_CMDX.lsp"],
  "recentProjects": ["D:\\FreePress\\APP"]
}
```

设计原则：

- **读写全 try/catch**，配置坏了就当没有，绝不影响 IDE 启动。
- 主题名用 `UnsafeRelaxedJsonEscaping` 序列化，`Dark+` 不会变成 `\u002B`，用户能手改。
- `RecentFiles` / `RecentProjects` 去重前先 `Path.GetFullPath` 归一化 ——
  否则同一个文件写成 `D:/x/a.lsp` 和 `D:\x\a.lsp` 会在"打开最近"里出现两次。
- 上限 15 条，最新的在最前。

改一项就 `Save()` 一次（文件很小，没有性能问题）。

---

## 6. 系统标题栏跟随深浅色

Win32 的标题栏默认不跟 WPF 主题。`ThemeManager.ApplyTitleBar` 用
`DwmSetWindowAttribute` + `DWMWA_USE_IMMERSIVE_DARK_MODE`：

```csharp
private const int DwmwaUseImmersiveDarkMode = 20;      // Windows 10 20H1+
private const int DwmwaUseImmersiveDarkModeOld = 19;   // 1909 及更早
```

两个值都试一遍，哪个成功用哪个。窗口句柄还没建时挂 `SourceInitialized` 再试，
否则启动瞬间标题栏是白的，切主题后才变。

---

## 7. 自测与回归

| 命令 | 检查什么 |
|---|---|
| `FreePressIde.exe --menutest` | 菜单/命令/快捷键的有效性（见下） |
| `FreePressIde.exe --autoshot` | 离屏截图到 `%LOCALAPPDATA%\FreePressIde\shots\autoshot.png`，日志里带 `theme=`、`wrap=`、`fontSize=`、`panel=` |
| `FreePressIde.exe --autoshot --open <file>` | 同上，并打开一个文件（能核对编辑器着色与字号） |
| `FreePressIde.exe --autoshot --debugdemo` | 往底部"调试"页塞示例数据再截图，核对局部变量/调用栈/监视三块的可读性 |
| `FreePressIde.exe --autoshot --veilhold` | 故意不撤启动遮罩，核对"刚进入时"那一屏是不是主题底色 |
| `FreePressIde.exe --menushot [菜单名]` | 展开主菜单后**屏幕截图**（Popup 是独立 HWND，离屏渲染截不到），核对菜单/子菜单有没有白底 |

`--menutest` 会核对：

1. 七种工程节点（工程根 / 文件夹 / `.lsp` / `.cs` / `.xaml` / `.dcl` / 不存在）都能构造出右键菜单；
2. 菜单项 Header 非空、无重复、无相邻分隔线；
3. 大纲 / 构建输出 / 查找引用 / 监视四个面板都有非空右键菜单；
4. 命令面板的 Id 唯一、都有标题，并按来源分组打印条数；
5. **界面声明的每个 `InputGestureText` 都真的在按键表里实现**
   （`Ctrl+Z/Ctrl+Y` 由 AvalonEdit 内置处理，算已实现）。

第 5 项是防回归的重点：以前菜单上写着 `Ctrl+Enter`、`Ctrl+Shift+F`，
但按键表里没实现 —— 用户按了没反应，菜单点了却能用的"孤立快捷键"。

---

## 8. 新增一个二级窗口的检查清单

1. 构造函数末尾 `IdeTheme.Apply(this); IdeTheme.Whole(this);`
2. 所有容器 `FillPanel` / `Back`，所有文字 `Fore` / `ForeDim`，边框 `Outline`
3. 输入框用 `Input`，列表用 `List`
4. 有 AvalonEdit 的话：`ThemeManager.Instance.TrackEditor(editor)`，
   `Closed` 时 `UntrackEditor(editor)`
5. XAML 里不要出现 `#RRGGBB` 字面量，改 `{DynamicResource Ide…Brush}`
6. 设计画布（DCL / XAML 设计面）保持白色，别套主题
7. 加一个 `--xxxshot` 截图入口，深色浅色各截一张人工核对

---

## 9. 主题持久化（"切了重启又变浅色"的修复）

之前只有"应用主题"这一步，没有"记住主题"：

- 导入主题只 `Register` 到内存，磁盘上没有文件；重启后 `ApplyThemeByName` 找不到，直接静默跳过，
  于是界面退回硬编码的浅色。
- `ide.json` 里虽然写了 `theme`，但应用的时机在主题注册之前。

现在的链路（`MainWindow.Features.cs`）：

1. `InitializeFeatures()` 里 `LoadUserThemes()` 先扫并注册
   `<程序目录>\themes`、`~/.freepress/themes` 下的 `*.json` / `*.jsonc`；
2. 再 `ApplyThemeByName(_settings.Theme)`；
3. 应用成功 → 同步勾选「主题」菜单的深/浅项 + `_settings.Save()`；
4. 应用失败 → `Log` + 状态栏明确写"找不到主题 X，已回退到内置浅色"，不再静默。

`ImportTheme` 也改了：先把选中的文件**复制**到 `~/.freepress/themes/<安全文件名>.json`，
再从副本加载并应用。这样主题文件本身成为持久化的事实来源，`ide.json` 只记名字。

窗口关闭时还有 `SavePreferencesNow()` 兜底存盘（`MainWindow.Closing`），
避免异常退出时最后一次改动丢掉。

## 10. 视觉回归入口一览

| 入口 | 产物 | 用途 |
|---|---|---|
| `--autoshot [--theme dark\|light] [--open 文件]` | `autoshot.png` + `autoshot.log` | 主窗口整体布局、主题、语法高亮 |
| `--autoshot --debugdemo` | 同上（带调试面板示例数据） | 三块调试面板的底色与文字对比度 |
| `--autoshot --veilhold` | 同上（遮罩保持） | "刚进入时"有没有白屏 |
| `--windowshot functionlib\|obfuscation\|aidiscovery\|extensions` | `shot_<name>.png` | 二级窗口布局，兼作"打开不闪退"检查 |
| `--windowshot <名字> --blur` | 同上（窗口失焦后截） | 列表失去焦点时选中行会不会变白 |
| `--tabshot <n> [--openlist a\|b\|c]` | `tabshot.png` | 标签右键菜单（关闭其他/右侧/全部…），顺便验证多标签 |
| `--menushot [菜单名]` | `menushot.png` | 菜单/子菜单底色（唯一需要屏幕截图的入口） |
| `--pickershot` | `picker_shot.png` | 通用选择器（命令面板/快速打开/大纲共用） |
| `--gitshot` | `git_shot.png` | 源代码管理面板 |

所有产物统一写在 `%LOCALAPPDATA%\FreePressIde\`（`shots\` 与 `logs\` 两个子目录），
不再往 `D:\FreePress` 根目录丢 png/log —— 见 `src/Infrastructure/IdePaths.cs`。

`--windowshot` 失败会写 `CTOR_FAIL`（构造异常）或 `FAIL`（渲染异常）到 `windowshot.log`，
不会静默退出 —— 之前的"用户函数库打开闪退"就是因为二级窗口构造异常没人接。
