# Fdcl CAD 互动 API（`fdcl:cad-*`）

在 AutoLISP 里直接读取图档信息、读写实体与图层、发命令、调系统变量、做选择集，
不必绕 `vlax` / `vla-*`。全部原语由 `FreePressIde.Fdcl.dll` 提供，AutoCAD / 中望 / 浩辰三端同一套写法。

这层是 FDCL 的便利扩展，**不替代 AutoLISP 内置函数**：已有 `ssget` / `entget` / `command` 写法的老代码
照常用原生即可，不必迁到 `cad-*`；`cad-*` 适合需要「一套代码跑三端、不引入 `vlax`、与 `fdcl:ui-*`
同风格」的场合（尤其是 FDCL 界面回调里读写图纸）。

> 返回值约定与 `fdcl:ui-*` 一致：单个字符串/数字返回的表在 AutoLISP 里是单元素表，
> 取标量用 `(car ...)`；布尔真值同样表现成 `(T)`，在 `if` / `when` 里照常为真，要严格比较可 `(car ...)`；
> 关联表 `(("key" "值") ...)` 可直接 `(cdr (assoc "key" alist))`；
> 其它列表（句柄列表、图层表）是普通 LISP 表。无活动文档或参数非法时返回 `nil`，不抛异常。
>
> 共 81 个原语：基础 33 个（第 1–6 节）+ 扩展 33 个（第 7–11 节，条件查询 / 更多图元 /
> 几何变换 / 块属性 / XData / 符号表 / 布局视图 / 文件）+ 第三批 15 个（第 12 节，
> 几何辅助 / 标注 / 包围盒 / 批量改字改层 / 块重命名 / 外部参照）。

## 1. 图档 / 系统变量

| 函数 | 说明 |
| --- | --- |
| `(fdcl:cad-info)` | 当前图档信息关联表：`name` `path` `dwgname` `dwgprefix` `version` `product` `layer` `units` `docs` `entities` `extents`（`"minx,miny,maxx,maxy"`） |
| `(fdcl:cad-extents)` | 模型空间范围 `(minx miny maxx maxy)`；没有可量取实体时返回 `nil` |
| `(fdcl:cad-var "CLAYER")` | 读系统变量；数字返回数值，其它返回字符串 |
| `(fdcl:cad-setvar "CLAYER" "0")` | 写系统变量（能解析成数值的按数值传），返回 `T` / `nil` |
| `(fdcl:cad-docs)` | 已打开图形名列表 |
| `(fdcl:cad-switch "Drawing1.dwg")` | 切换活动文档，返回 `T` / `nil` |

## 2. 命令 / LISP 桥 / 视图

| 函数 | 说明 |
| --- | --- |
| `(fdcl:cad-command "_.LINE 0,0 100,0 ")` | 把命令串送到 CAD 命令行执行 |
| `(fdcl:cad-lisp "(setvar \"CLAYER\" \"0\")")` | 在 CAD 里求值 AutoLISP 表达式 |
| `(fdcl:cad-echo "文本")` | 写到命令行历史 |
| `(fdcl:cad-regen)` | 执行 `REGEN` |
| `(fdcl:cad-undo "begin")` | 撤销分组：`begin` / `end` / `mark` / `back` |
| `(fdcl:cad-zoom "extents")` | 视图缩放：`extents` `all` `previous` `window x1 y1 x2 y2` `scale 2` `object 句柄` |
| `(fdcl:cad-save)` | 对已有文件名的图形执行 `QSAVE`；新图未保存返回 `nil` |

## 3. 命令行交互提示

| 函数 | 说明 |
| --- | --- |
| `(fdcl:cad-getstring "提示")` | 用户输入字符串；取消返回 `nil` |
| `(fdcl:cad-getpoint "拾取点")` | 返回 `"x,y,z"`；取消返回 `nil` |
| `(fdcl:cad-getreal "输入数值")` | 返回实数；取消返回 `nil` |
| `(fdcl:cad-getint "输入整数")` | 返回整数；取消返回 `nil` |
| `(fdcl:cad-pick "选择对象")` | 点选单个实体，返回句柄字符串；取消返回 `nil` |

## 4. 选择集

| 函数 | 说明 |
| --- | --- |
| `(fdcl:cad-select)` / `(fdcl:cad-select "pick")` | 交互选择，返回句柄列表；取消或无对象返回 `nil` |
| `(fdcl:cad-select "all" "LINE,ARC")` | 模型空间全部（可按类型过滤）；类型同时认类名 `Line`/`DBText` 与 DXF 名 `LINE`/`TEXT`，支持 `*` / `?` 通配、逗号分隔 |
| `(fdcl:cad-select "pickfirst" "*TEXT")` | 当前预选集（先选对象再执行命令） |
| `(fdcl:cad-entities ["过滤"])` | 直接枚举模型空间实体句柄，不弹交互 |

## 5. 实体读写与创建

| 函数 | 说明 |
| --- | --- |
| `(fdcl:cad-entity "句柄")` | 实体信息关联表：`handle` `type` `layer` `color` `linetype` `visible` `extents`；按类型附带 `text` `height` `width` `position` `rotation`（度）`name` `scale` `start` `end` `length` `center` `radius`；多段线 `closed` `vertices` `length`、圆弧 `center` `radius` `startangle` `endangle` `length`、点 `position`、块属性 `tag` `text`、椭圆 `center` `ratio` `majorradius` |
| `(fdcl:cad-entity-set "句柄" "属性" "值")` | 改属性：`layer` `color`（ACI 0–256 或 `ByLayer`/`ByBlock`）`linetype` `visible` `text` `position`（`"x,y[,z]"`）`height` `rotation`（度）`radius` `start` `end` `scale`；扩展：`closed`（多段线闭合）`width`（MText 宽度）`startangle` / `endangle`（圆弧起止角，度） |
| `(fdcl:cad-entity-delete "句柄")` | 删除单个或多个（传句柄表 `'("h1" "h2")`），返回删除个数 |
| `(fdcl:cad-add-line x1 y1 x2 y2)` | 在模型空间画直线，返回新句柄 |
| `(fdcl:cad-add-circle cx cy r)` | 画圆，返回新句柄 |
| `(fdcl:cad-add-text x y "内容" [字高] [图层])` | 单行文字，字高默认 2.5，返回新句柄 |
| `(fdcl:cad-insert "块名" x y [缩放] [旋转角度])` | 插入块参照，返回新句柄；块不存在返回 `nil` |

## 6. 图层与块表

| 函数 | 说明 |
| --- | --- |
| `(fdcl:cad-layers)` | 图层表：每项 `(名称 启用 frozen locked 颜色号 线型名)`（启用/冻结/锁定用 `"1"`/`"0"`） |
| `(fdcl:cad-layer-info "图层名")` | 关联表：`name` `on` `off` `frozen` `locked` `color` `linetype` `plottable` |
| `(fdcl:cad-layer-create "名称" [颜色号] [线型])` | 新建图层，已存在返回 `T` |
| `(fdcl:cad-layer-current "名称")` | 设为当前图层（`CLAYER`） |
| `(fdcl:cad-layer-set "名称" "属性" "值")` | 改属性：`on`/`off` `frozen` `locked` `color` `linetype` `plottable` |
| `(fdcl:cad-layer-delete "名称")` | 删除空图层（`"0"` 与当前图层拒绝） |
| `(fdcl:cad-layer-state "图层名或通配模式" "on\|off\|freeze\|thaw\|lock\|unlock")` | 按名称/通配/逗号列表批量改状态，返回实际变更的图层数；不冻结当前图层与 `"0"` 层，不锁定 `"0"` 层 |
| `(fdcl:cad-blocks)` | 块定义名列表 |

## 7. 条件查询与空间选择（v2）

| 函数 | 说明 |
| --- | --- |
| `(fdcl:cad-find "type=LINE,*TEXT" "layer=0,WALLS*" "text=*abc*" "color=1" "space=model" "limit=50")` | 按 `key=value` 条件查实体，返回句柄列表；条件间为「与」。键：`type`（类名/DXF 名通配）`layer` `text`（DBText/MText/块属性/块名）`color`（ACI 或 `ByLayer`/`ByBlock`）`space`（`model` 默认 / `paper` 所有图纸空间 / `all`）`limit` |
| `(fdcl:cad-select-window x1 y1 x2 y2 ["window"\|"crossing"] [类型过滤])` | 矩形框选（`window` 窗内 / `crossing` 窗交），返回句柄列表 |
| `(fdcl:cad-select-polygon '("0,0" "100,0" "100,100" "0,100") ["window"\|"crossing"] [类型过滤])` | 多边形框选（至少 3 个顶点），返回句柄列表 |

## 8. 图元创建扩展与几何变换（v2）

| 函数 | 说明 |
| --- | --- |
| `(fdcl:cad-add-mtext x y "内容" [字高=2.5] [宽度=0] [图层])` | 多行文字，返回新句柄 |
| `(fdcl:cad-add-polyline '("0,0" "10,0" "10,10") [闭合=T/nil] [图层])` | 轻量多段线（点串也可是换行/`\|` 分隔的字符串），至少 2 点，返回新句柄 |
| `(fdcl:cad-add-arc cx cy 半径 起始角 终止角 [图层])` | 圆弧（角度为度、逆时针；跨 0° 自动展开，起止相同视为 360°），返回新句柄 |
| `(fdcl:cad-add-point x y [z \| 图层] [图层])` | 点对象，返回新句柄 |
| `(fdcl:cad-add-ellipse cx cy 长半轴 短长比 [旋转角=0] [图层])` | 椭圆（短长比 = 短半轴/长半轴，取值 `(0,1]`），返回新句柄 |
| `(fdcl:cad-move 句柄\|句柄表 dx dy [dz])` | 平移，返回成功个数 |
| `(fdcl:cad-copy 句柄\|句柄表 dx dy [dz])` | 复制（克隆并平移），返回新句柄列表 |
| `(fdcl:cad-rotate 句柄\|句柄表 基点X 基点Y 角度)` | 绕基点旋转（度，逆时针），返回成功个数 |
| `(fdcl:cad-scale 句柄\|句柄表 基点X 基点Y 比例)` | 绕基点等比缩放（比例 > 0），返回成功个数 |
| `(fdcl:cad-mirror 句柄\|句柄表 x1 y1 x2 y2 [删除原对象=T/nil，默认 nil])` | 沿两点确定的轴镜像，返回镜像生成的新句柄列表 |
| `(fdcl:cad-explode "句柄" [删除原对象=T/nil，默认 T])` | 分解实体并把子图元追加到原属主空间/块定义，返回子图元句柄列表；无用子图元时返回 `nil` 且不删除原对象 |

## 9. 块定义与块属性（v2）

| 函数 | 说明 |
| --- | --- |
| `(fdcl:cad-block-info "块名")` | 关联表：`name` `base`（基点）`entities`（实体数）`attribdefs`（属性定义数）`layout` `anonymous` `hasattribs` `contents`（定义内图元类型清单，逗号分隔） |
| `(fdcl:cad-block-create "块名" [基点X=0] [基点Y=0])` | 新建空块定义，返回 `T` / `nil`；`*` 开头的布局/匿名块名拒绝 |
| `(fdcl:cad-block-delete "块名")` | 删除未被引用的块定义，返回 `T` / `nil`；布局块与被参照块拒绝 |
| `(fdcl:cad-attribs 块参照句柄)` | 块参照属性关联表 `(("TAG" "值") ...)` / `nil` |
| `(fdcl:cad-attrib-set 块参照句柄 "TAG" "新值")` | 按标记改块属性文字，返回 `T` / `nil` |

## 10. 扩展数据 XData（v2）

| 函数 | 说明 |
| --- | --- |
| `(fdcl:cad-xdata-set 句柄 "APPNAME" 值1 值2 ...)` | 写扩展数据，返回 `T` / `nil`。值映射：字符串→`1000`、整数→`1070`（超出 short 用 `1071`）、实数→`1040`、`T`/`nil`→`1071`（1/0）、2~3 个数字的表→`1010` 点；应用名不存在时自动注册 `RegApp` |
| `(fdcl:cad-xdata-get 句柄 ["APPNAME"])` | 读扩展数据，返回嵌套列表，每项 `(应用名 类型码 "值")`；不传应用名读全部，`1010` 点值序列化为 `"x,y,z"`；无数据返回 `nil` |
| `(fdcl:cad-xdata-clear 句柄 ["APPNAME"])` | 清空全部或指定应用的扩展数据（幂等），返回 `T` / `nil` |

## 11. 符号表 / 布局 / 视图 / 文件（v2）

| 函数 | 说明 |
| --- | --- |
| `(fdcl:cad-linetypes)` | 线型名列表 |
| `(fdcl:cad-textstyles)` | 文字样式名列表 |
| `(fdcl:cad-dimstyles)` | 标注样式名列表 |
| `(fdcl:cad-linetype-load "线型名" "acadiso.lin 路径")` | 从线型文件加载线型，返回 `T` / `nil` |
| `(fdcl:cad-layer-rename "旧名" "新名")` | 重命名图层（`"0"` 拒绝、非法字符/重名拒绝），返回 `T` / `nil` |
| `(fdcl:cad-layouts)` | 布局名列表（含 `Model`） |
| `(fdcl:cad-layout)` | 读当前布局名（`CTAB`） |
| `(fdcl:cad-layout "Layout1")` | 切换当前布局，返回 `T` / `nil` |
| `(fdcl:cad-view)` | 当前视图关联表：`center`（`"x,y"`）`height` `width` `direction` `target` `perspective` |
| `(fdcl:cad-view-set 中心X 中心Y 视图高度 [视图宽度])` | 设置当前视图中心与高度（不传宽度按原宽高比换算），返回 `T` / `nil` |
| `(fdcl:cad-open "完整路径.dwg")` | 在 CAD 中打开已有图形，返回 `T` / `nil` |
| `(fdcl:cad-saveas "路径.dwg")` | 当前图形另存为（无扩展名补 `.dwg`，目录不存在返回 `nil`），返回 `T` / `nil` |

## 12. 几何辅助 / 标注 / 批量修改 / 外部参照（v3）

| 函数 | 说明 |
| --- | --- |
| `(fdcl:cad-geom-dist x1 y1 x2 y2)` | 两点距离（实数） |
| `(fdcl:cad-geom-angle x1 y1 x2 y2)` | 点1指向点2的方向角（实数，度，逆时针 0–360）；两点重合返回 `nil` |
| `(fdcl:cad-geom-polar x y 角度 距离)` | 极坐标点，返回 `"x,y,z"`（角度为度） |
| `(fdcl:cad-geom-mid x1 y1 x2 y2)` | 两点中点，返回 `"x,y,z"` |
| `(fdcl:cad-add-dimlinear x1 y1 x2 y2 尺寸线x 尺寸线y [旋转角度=0] [文字])` | 线性（旋转）标注，返回新句柄；使用当前标注样式，`文字` 省略按样式默认 |
| `(fdcl:cad-add-dimaligned x1 y1 x2 y2 尺寸线x 尺寸线y [文字])` | 对齐标注，返回新句柄 |
| `(fdcl:cad-add-dimradial cx cy 半径 角度 [引线长=半径×0.5] [文字])` | 半径标注（圆心 + 角度决定圆上点），返回新句柄 |
| `(fdcl:cad-entity-bounds "句柄")` | 实体包围盒 `"minx,miny,maxx,maxy"`；非图形实体/无范围返回 `nil` |
| `(fdcl:cad-replace-text "旧" "新" [类型过滤=TEXT,MTEXT] [图层过滤])` | 模型空间文字批量替换（子串、区分大小写），返回替换的实体数；未命中返回 `nil` |
| `(fdcl:cad-set-layer 句柄\|句柄表 "图层名")` | 批量改图层（单句柄或句柄表，图层须已存在），返回实际改动数；无改动返回 `nil` |
| `(fdcl:cad-block-rename "旧名" "新名")` | 重命名块定义（布局块/外部参照/`*` 开头/重名拒绝），返回 `T` / `nil` |
| `(fdcl:cad-block-entities "块名")` | 块定义内实体句柄列表；空块或块不存在返回 `nil` |
| `(fdcl:cad-xrefs)` | 外部参照表：每项 `(块名 路径 叠加"1/0" 已卸载"1/0")`；没有外部参照返回 `nil` |
| `(fdcl:cad-xref-attach "dwg路径" ["块名"] x y [缩放=1] [旋转角度=0])` | 附着外部参照（`块名` 省略取文件名），返回块参照句柄；文件不存在/块名已占用/`*` 开头返回 `nil` |
| `(fdcl:cad-xref-detach "块名")` | 拆离外部参照（要求已无块参照引用、非外部参照拒绝），返回 `T` / `nil` |

## 13. 示例

```lisp
;; 读图档信息
(setq info (fdcl:cad-info))
(princ (strcat "\n当前图：" (cdr (assoc "name" info))
               "，实体数 " (cdr (assoc "entities" info))))

;; 画一条线并改到新图层
(fdcl:cad-layer-create "FDCL-DEMO" 3)
(setq h (car (fdcl:cad-add-line 0 0 100 0)))
(fdcl:cad-entity-set h "layer" "FDCL-DEMO")
(fdcl:cad-entity-set h "color" "1")
(princ (cdr (assoc "length" (fdcl:cad-entity h))))

;; 交互选择直线并统一改色
(if (setq ss (fdcl:cad-select "pick" "LINE"))
  (foreach h ss (fdcl:cad-entity-set h "color" "ByLayer")))

;; 遍历模型空间所有文字
(foreach h (fdcl:cad-entities "*TEXT")
  (princ (strcat "\n文字：" (cdr (assoc "text" (fdcl:cad-entity h))))))

;; v2：按条件查询 + 复制旋转 + XData 标记
(if (setq lines (fdcl:cad-find "type=LINE" "layer=FDCL-DEMO" "limit=10"))
  (progn
    (setq copies (fdcl:cad-copy lines 0 50))
    (fdcl:cad-rotate copies 0 50 45)
    (if copies (fdcl:cad-xdata-set (car copies) "FDCL" "copied" 2 3.14 '(0 0 0)))))

;; v2：建块 → 插入 → 读属性 → 分解
(fdcl:cad-block-create "FDCL-BLK" 0 0)
(princ (cdr (assoc "contents" (fdcl:cad-block-info "FDCL-BLK"))))

;; v3：几何辅助 + 标注 + 批量替换文字 + 改图层 + 外部参照
(setq d (car (fdcl:cad-geom-dist 0 0 30 40)))            ; 50.0
(setq mid (car (fdcl:cad-geom-mid 0 0 30 40)))           ; "15,20,0"
(setq hDim (car (fdcl:cad-add-dimlinear 0 0 100 0 0 -20 0 "L=100")))
(if (setq n (fdcl:cad-replace-text "旧标题" "新标题" "TEXT,MTEXT" "FDCL-DEMO"))
  (princ (strcat "\n替换了 " (itoa n) " 个文字")))
(if (setq hs (fdcl:cad-find "type=LINE" "layer=FDCL-DEMO"))
  (fdcl:cad-set-layer hs "0"))
(princ (cdr (assoc "type" (fdcl:cad-entity (car (fdcl:cad-block-entities "FDCL-BLK"))))))
(fdcl:cad-xrefs)
```

现成脚本：

- `examples/fdcl-cad-demo.lsp`：`FDCAD` / `FDCADDEMO` / `FDCADPICK`（基础 33 个原语）
- `examples/fdcl-cad-v2-demo.lsp`：`FDCADGEOM` / `FDCADXFORM` / `FDCADQUERY` / `FDCADX`（扩展 33 个原语）
- `examples/fdcl-cad-v3-demo.lsp`：`FDCADV3` / `FDCADTEXT` / `FDCADXREF`（第三批 15 个原语）

## 14. 注意

- `cad-command` / `cad-lisp` / `cad-zoom` / `cad-regen` / `cad-undo` 通过 CAD 命令行排队执行（`SendStringToExecute`），
  返回时命令可能尚未执行完；需要结果时把后续逻辑放到对应命令完成之后。
- 所有写操作都在独立事务里提交，失败会回滚并在命令行打印 `[fdcl:cad] ...` 原因。
- `cad-entity-set` 只接受表中列出的属性；不支持的属性或实体类型返回 `nil`。
- `cad-find` 的 `space` 默认只查模型空间，查布局里的实体传 `"space=paper"` 或 `"space=all"`；
  没有匹配项返回 `nil`（空列表在 AutoLISP 里等同 nil，可用 `(if ...)` 直接判断）。
- `cad-select-window` / `cad-select-polygon` 依赖 `Editor.SelectWindow*`，必须在 CAD 交互上下文中执行。
- `cad-xdata-set` 的值总长度受 CAD XData 大小限制（约 16KB）；同一实体上同一应用的数据会整体替换。
- `cad-open` / `cad-saveas` 涉及真实文件与文档切换，建议放在命令开始时执行，不要在事务/回调中间调用。
- `cad-explode` 默认删除原实体，保留原对象请显式传 `nil`；不支持的实体（如普通直线）返回 `nil`。
- `cad-geom-*` 是纯数学辅助，不依赖活动文档，可在任意 LISP 表达式里直接调用；距离/角度返回实数，
  点坐标返回 `"x,y,z"` 字符串（与 `cad-getpoint` 同格式，可直接回传给其它 `cad-*` 原语）。
- 标注三个原语使用当前标注样式（`DIMSTYLE`）；需要别的样式先 `(fdcl:cad-setvar "DIMSTYLE" "ISO-25")`。
- `cad-replace-text` 只处理模型空间的单行/多行文字，按字面子串替换（区分大小写、不支持通配）；
  MText 里的格式控制码按原样保留，替换串含 `\` 等格式符时请注意。
- `cad-set-layer` 的目标图层必须已存在（先用 `cad-layer-create`），已在目标图层的实体不计入返回值。
- `cad-xref-attach` 的路径必须是本机存在的 `.dwg`；`cad-xref-detach` 前需先删掉图上所有该参照的块参照
  （可用 `cad-find "type=INSERT"` 配合 `cad-entity-delete`），否则 CAD 会拒绝并返回 `nil`。
- 大图里按类型/图层过滤时，通配匹配走线性算法并按过滤串缓存拆分结果，不会为每个实体重建正则。
- **FDCL 对话框期间的使用边界**：`cad-getstring` `cad-getpoint` `cad-getreal` `cad-getint` `cad-pick`、
  `cad-select` 的 `"pick"` / `"pickfirst"`、`cad-command` `cad-lisp` `cad-zoom` `cad-regen` `cad-undo`，
  以及 `cad-open` `cad-saveas` `cad-switch` 依赖命令行交互或文档切换，**不要在 `fdcl:ui-*` 表单显示期间或
  回调里调用**（对话框模态占用命令行，命令会排队到关窗后才执行；切文档会让当前表单的上下文失效）。
  把它们放在 `fdcl:ui-show` 之前或 `fdcl:ui-close` 之后。
  表单显示期间需要和图纸交换数据时，用读写实体/图层/块/系统变量的那批原语（`cad-info` `cad-entity`
  `cad-entity-set` `cad-add-*` `cad-move` 等事务式操作）以及纯计算的 `cad-geom-*`；它们不依赖命令行输入。
- 这是 FDCL 自研的 CAD 扩展层（`fdcl:cad-*`），不属于 OpenDCL 530 个 `dcl-*` 兼容面；能跑 `dcl-*` 的老脚本
  不需要改，也不会因为加载 FDCL 多出这些函数名而冲突。
