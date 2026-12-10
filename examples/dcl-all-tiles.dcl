// dcl-all-tiles.dcl
// 目的：一张图覆盖 FreePress DCL 设计器支持的全部标准瓦片。
// 用法：先加载 dcl-all-tiles.lsp，再执行 DCLALL。
// 注意：这是标准 AutoCAD DCL，不依赖 FDCL 运行时。

all_tiles : dialog {
  label = "DCL 全瓦片示例（标准 DCL）";
  : column {
    : text { label = "1. 容器：row / column / boxed_* / radio_*"; }

    : boxed_row {
      label = "分组行 boxed_row";
      : text { label = "左"; }
      : edit_box { key = "eb_boxed_row"; edit_width = 12; value = "可编辑"; }
      : button { key = "btn_boxed_row"; label = "按钮"; }
    }

    : row {
      : boxed_column {
        label = "分组列 boxed_column";
        : text { label = "第一行"; }
        : text { label = "第二行"; }
      }
      : column {
        : text { label = "普通 column"; }
        : toggle { key = "tg_demo"; label = "开关（toggle）"; value = "1"; }
      }
    }

    : boxed_radio_row {
      label = "分组单选行 boxed_radio_row";
      : radio_button { key = "rb_a"; label = "方案 A"; value = "1"; }
      : radio_button { key = "rb_b"; label = "方案 B"; }
    }

    : boxed_radio_column {
      label = "分组单选列 boxed_radio_column";
      : radio_button { key = "rb_c"; label = "粗加工"; value = "1"; }
      : radio_button { key = "rb_d"; label = "精加工"; }
    }

    : radio_row {
      : radio_button { key = "rb_e"; label = "左对齐"; value = "1"; }
      : radio_button { key = "rb_f"; label = "右对齐"; }
    }

    : radio_column {
      : radio_button { key = "rb_g"; label = "毫米"; value = "1"; }
      : radio_button { key = "rb_h"; label = "英寸"; }
    }

    : text { label = "2. 输入与选择"; }

    : row {
      : edit_box {
        key = "eb_name";
        label = "名称:";
        edit_width = 18;
        value = "FreePress";
      }
      : edit_box {
        key = "eb_width";
        label = "宽度:";
        edit_width = 10;
        value = "100";
      }
    }

    : row {
      : popup_list {
        key = "pl_material";
        label = "材料:";
        edit_width = 16;
      }
      : list_box {
        key = "lb_layers";
        label = "图层:";
        width = 24;
        height = 3;
        multiple_select = true;
      }
    }

    : row {
      : slider {
        key = "sl_tolerance";
        label = "公差:";
        min_value = "0";
        max_value = "100";
        value = "35";
        width = 26;
      }
      : image_button {
        key = "ib_pick";
        label = "拾取";
        width = 10;
        height = 3;
      }
    }

    : text { label = "3. 文本、段落、拼接、图像与占位"; }

    : paragraph {
      value = "paragraph 用于多行说明文字；concatenate 用于文字和控件混排；image 用于矢量预览。";
      width = 52;
    }

    : concatenate {
      : text_part { value = "拼接："; }
      : edit_box { key = "eb_concat"; edit_width = 12; value = "混排"; }
      : text_part { value = "（text_part + edit_box）"; }
    }

    : row {
      : image {
        key = "img_preview";
        width = 30;
        height = 8;
      }
      : column {
        : spacer_0 { }
        : spacer_1 { }
        : spacer { width = 2; height = 1; }
        : text { label = "spacer_0 / spacer_1 / spacer"; }
      }
    }

    : text { label = "4. 错误行与复合按钮"; }

    : errtile { key = "err_msg"; }

    : ok_cancel_help { }
  }
}

// 复合按钮分别放在独立对话框：同一对话框里重复 accept/cancel 键会冲突。
only_dialog : dialog {
  label = "ok_only";
  : column {
    : text { label = "只有确定按钮。" ; }
    : ok_only { }
  }
}

cancel_dialog : dialog {
  label = "ok_cancel";
  : column {
    : text { label = "标准确定/取消。" ; }
    : ok_cancel { }
  }
}

ertile_dialog : dialog {
  label = "ok_cancel_ertile";
  : column {
    : text { label = "带错误行的确定/取消。" ; }
    : errtile { key = "err_ertile"; }
    : ok_cancel_ertile { }
  }
}

// 第二个对话框：验证一个 .dcl 文件可以放多个 dialog。
second_dialog : dialog {
  label = "DCL 第二对话框";
  : column {
    : text { label = "同一个文件里的第二个 dialog。"; }
    : edit_box { key = "eb_second"; label = "备注:"; edit_width = 28; }
    : ok_cancel { }
  }
}
