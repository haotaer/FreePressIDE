using System;
using System.Collections.Generic;

namespace FreePressIde.Fdcl
{
    /// <summary>
    /// Fdcl 属性目录：包含所有 OpenDCL 控件和属性的中英对照表。
    /// 参考 OpenDCL 的完整控件属性集，并扩展支持 .NET 增强属性。
    /// </summary>
    public static class FdclPropertyCatalog
    {
        /// <summary>属性中英对照表（英文属性名 → 中文名）。</summary>
        public static readonly Dictionary<string, string> AttrNames =
            new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            // 常用属性
            { "key", "键名(key)" },
            { "label", "标签(label)" },
            { "value", "初始值(value)" },
            { "caption", "标题(caption)" },
            { "tooltip", "工具提示(tooltip)" },
            // 布局属性
            { "left", "左坐标(left)" },
            { "top", "上坐标(top)" },
            { "right", "右坐标(right)" },
            { "bottom", "下坐标(bottom)" },
            { "width", "宽度(width)" },
            { "height", "高度(height)" },
            { "min_width", "最小宽度(min_width)" },
            { "min_height", "最小高度(min_height)" },
            { "max_width", "最大宽度(max_width)" },
            { "max_height", "最大高度(max_height)" },
            { "margin", "外边距(margin)" },
            { "padding", "内边距(padding)" },
            { "edit_width", "编辑框宽度(edit_width)" },
            { "edit_height", "编辑框高度(edit_height)" },
            { "edit_limit", "编辑框字符上限(edit_limit)" },
            { "alignment", "对齐(alignment)" },
            { "horizontal_alignment", "水平对齐(horizontal_alignment)" },
            { "vertical_alignment", "垂直对齐(vertical_alignment)" },
            { "fixed_width", "固定宽度(fixed_width)" },
            { "fixed_height", "固定高度(fixed_height)" },
            { "children_alignment", "子项对齐(children_alignment)" },
            { "children_fixed_width", "子项固定宽度(children_fixed_width)" },
            { "children_fixed_height", "子项固定高度(children_fixed_height)" },
            { "children_spacing", "子项间距(children_spacing)" },
            // 外观属性
            { "background", "背景色(background)" },
            { "accent", "强调色(accent)" },
            { "accent_color", "强调色(accent_color)" },
            { "variant", "按钮层级(variant: primary/secondary)" },
            { "placeholder", "占位提示(placeholder)" },
            { "placeholder_color", "占位颜色(placeholder_color)" },
            { "shadow", "投影(shadow: #000000,8,0.35,4)" },
            { "glow", "外发光(glow: #22C55E,12,0.8)" },
            { "gradient", "渐变底色(gradient: #FF5F6D|#FFC371)" },
            { "gradient_angle", "渐变角度(gradient_angle: 45)" },
            { "icon", "图标(icon)" },
            { "image_align", "图片对齐(image_align)" },
            { "theme", "主题(theme: classic/light/dark)" },
            { "resizable", "可调整大小(resizable)" },
            { "topmost", "置顶(topmost)" },
            { "gap", "流式间距(gap)" },
            { "anchor", "锚定(anchor: left,right,top,bottom)" },
            { "shortcuts", "快捷键(shortcuts: enter=ok;escape=cancel)" },
            { "columns", "列定义(columns: 列A|列B)" },
            { "foreground", "前景色(foreground)" },
            { "background_color", "背景色(background_color)" },
            { "text_color", "文字颜色(text_color)" },
            { "border_color", "边框色(border_color)" },
            { "border_thickness", "边框粗细(border_thickness)" },
            { "corner_radius", "圆角(corner_radius)" },
            { "opacity", "不透明度(opacity)" },
            { "font_name", "字体名(font_name)" },
            { "font_size", "字号(font_size)" },
            { "font_weight", "字重(font_weight)" },
            { "font_style", "字体样式(font_style)" },
            { "font_bold", "粗体(font_bold)" },
            { "font_italic", "斜体(font_italic)" },
            { "font_underline", "下划线(font_underline)" },
            { "font_strikeout", "删除线(font_strikeout)" },
            // 交互属性
            { "is_enabled", "可用(is_enabled)" },
            { "is_active", "活动状态(is_active)" },
            { "visible", "可见(visible)" },
            { "is_visible", "是否可见(is_visible)" },
            { "is_read_only", "只读(is_read_only)" },
            { "is_tab_stop", "Tab停止(is_tab_stop)" },
            { "tab_index", "Tab序号(tab_index)" },
            { "focusable", "可聚焦(focusable)" },
            { "allow_drop", "允许拖放(allow_drop)" },
            { "allow_edit", "允许编辑(allow_edit)" },
            // 控件数据与行为（本轮按控件模板补齐）
            { "selectedindex", "选中索引(selectedindex)" },
            { "editable", "可编辑(editable)" },
            { "multiselect", "多选(multiselect)" },
            { "checkedindices", "勾选索引(checkedindices)" },
            { "rowheight", "行高(rowheight)" },
            { "canuseraddrows", "允许增行(canuseraddrows)" },
            { "readonly", "只读(readonly)" },
            { "isdefault", "默认按钮(isdefault)" },
            { "closes", "点击关窗(closes)" },
            { "imagesize", "图片尺寸(imagesize)" },
            { "tickfrequency", "刻度间隔(tickfrequency)" },
            { "issnaptotick", "吸附刻度(issnaptotick)" },
            { "showtext", "显示文字(showtext)" },
            { "selecteddate", "选中日期(selecteddate)" },
            { "format", "格式(format)" },
            { "textwrapping", "换行(textwrapping)" },
            { "navigateurl", "跳转地址(navigateurl)" },
            { "source", "图片源(source)" },
            { "iconsize", "图标尺寸(iconsize)" },
            { "filter", "文件过滤(filter)" },
            { "path", "路径(path)" },
            { "fontname", "字体名(fontname)" },
            { "steps", "步骤(steps)" },
            { "current", "当前步(current)" },
            { "accepttext", "确定按钮文字(accepttext)" },
            { "canceltext", "取消按钮文字(canceltext)" },
            { "helptext", "帮助按钮文字(helptext)" },
            { "errortext", "错误行文字(errortext)" },
            { "groupname", "单选组(groupname)" },
            { "ischecked", "已勾选(ischecked)" },
            { "passwordchar", "密码掩码(passwordchar)" },
            { "decimals", "小数位(decimals)" },
            { "step", "步长(step)" },
            { "multiline", "多行(multiline)" },
            { "textalignment", "文本对齐(textalignment)" },
            { "isreadonly", "富文本只读(isreadonly)" },
            { "url", "网页地址(url)" },
            // 事件属性
            { "action", "动作(action)" },
            { "on_clicked", "点击事件(on_clicked)" },
            { "on_changed", "改变事件(on_changed)" },
            { "on_selection_changed", "选择改变事件(on_selection_changed)" },
            { "on_double_clicked", "双击事件(on_double_clicked)" },
            { "on_key_down", "按键事件(on_key_down)" },
            { "on_mouse_down", "鼠标按下(on_mouse_down)" },
            { "on_mouse_up", "鼠标释放(on_mouse_up)" },
            { "on_mouse_move", "鼠标移动(on_mouse_move)" },
            { "on_focus", "获得焦点(on_focus)" },
            { "on_kill_focus", "失去焦点(on_kill_focus)" },
            { "on_close", "关闭事件(on_close)" },
            { "on_initialize", "初始化事件(on_initialize)" },
            { "on_size", "大小改变(on_size)" },
            { "on_draw", "绘制事件(on_draw)" },
            // 数值属性
            { "min_value", "最小值(min_value)" },
            { "max_value", "最大值(max_value)" },
            { "small_increment", "小步进(small_increment)" },
            { "big_increment", "大步进(big_increment)" },
            { "increment", "增量(increment)" },
            { "decimal_places", "小数位数(decimal_places)" },
            { "format_string", "格式字符串(format_string)" },
            { "tick_frequency", "刻度频率(tick_frequency)" },
            { "tick_marks", "刻度标记(tick_marks)" },
            // 按钮属性
            { "is_default", "默认按钮(is_default)" },
            { "is_cancel", "取消按钮(is_cancel)" },
            { "mnemonic", "助记符(mnemonic)" },
            // 列表属性
            { "list", "列表项(list)" },
            { "items", "项目(items)" },
            { "selected_item", "选中项(selected_item)" },
            { "selected_index", "选中索引(selected_index)" },
            { "multi_select", "多选(multi_select)" },
            { "multiple_select", "允许多选(multiple_select)" },
            { "show_grid", "显示网格线(show_grid)" },
            { "show_header", "显示表头(show_header)" },
            { "column_header", "列标题(column_header)" },
            { "column_width", "列宽(column_width)" },
            { "column_count", "列数(column_count)" },
            { "row_count", "行数(row_count)" },
            { "allow_sort", "允许排序(allow_sort)" },
            { "allow_resize", "允许调整列宽(allow_resize)" },
            // 颜色属性
            { "red", "红色(red)" },
            { "green", "绿色(green)" },
            { "blue", "蓝色(blue)" },
            { "alpha", "透明度(alpha)" },
            { "color", "颜色(color)" },
            // 图像属性
            { "image_path", "图片路径(image_path)" },
            { "image_index", "图片索引(image_index)" },
            { "image_list", "图片列表(image_list)" },
            { "stretch", "拉伸(stretch)" },
            // 树形属性
            { "tree_root", "树根(tree_root)" },
            { "expanded", "已展开(expanded)" },
            { "show_lines", "显示连线(show_lines)" },
            { "show_root_lines", "显示根连线(show_root_lines)" },
            // 选项卡属性
            { "tab_alignment", "选项卡对齐(tab_alignment)" },
            { "tab_count", "选项卡数量(tab_count)" },
            { "selected_tab", "选中选项卡(selected_tab)" },
            // 高级属性
            { "auto_complete", "自动补全(auto_complete)" },
            { "password_char", "密码字符(password_char)" },
            { "max_length", "最大长度(max_length)" },
            { "dock", "停靠(dock)" },
            { "context_menu", "右键菜单(context_menu)" },
            { "data_context", "数据上下文(data_context)" },
            { "style", "样式(style)" },
            { "tag", "标记(tag)" },
            { "name", "名称(name)" },
            { "title", "标题(title)" },
            { "header", "标题(header)" },
            { "content", "内容(content)" },
            { "text", "文本(text)" },
            { "orientation", "方向(orientation)" },
            { "wrap", "循环(wrap)" },
            { "is_checked", "是否选中(is_checked)" },
            { "is_three_state", "三态(is_three_state)" },
            { "is_pressed", "是否按下(is_pressed)" },
            { "is_expanded", "是否展开(is_expanded)" },
            { "is_selected", "是否选中(is_selected)" },
            { "window_opacity", "窗口透明度(window_opacity)" },
            { "enable_animation", "启用动画(enable_animation)" },
            { "animation_duration", "动画时长(animation_duration)" },
        };

        /// <summary>分类名中英对照。</summary>
        public static readonly Dictionary<string, string> CategoryNames =
            new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            { "常用", "常用" },
            { "布局", "布局" },
            { "外观", "外观" },
            { "交互", "交互" },
            { "事件", "事件" },
            { "数值", "数值" },
            { "列表", "列表" },
            { "高级", "高级" },
        };

        /// <summary>尝试获取属性的中文名。返回 false 表示不在对照表中。</summary>
        public static bool TryGetName(string englishName, out string chinese)
        {
            if (AttrNames.TryGetValue(englishName, out chinese)) return true;
            // 专有属性统一从默认值表兜底，避免两处各维护一份
            if (FdclDefaults.IsProprietary(englishName))
            {
                chinese = englishName + "(" + englishName + ")";
                return true;
            }
            return false;
        }

        /// <summary>属性的默认值/说明（专有参数才有）。</summary>
        public static string DescribeDefault(string englishName)
        {
            return FdclDefaults.IsProprietary(englishName) ? FdclDefaults.NoteOf(englishName) : null;
        }
    }
}

