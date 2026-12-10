// dcl-params.dcl
// 目的：一个接近真实项目的“冲压参数”对话框，演示常用 DCL 属性与回调。
// 配套：dcl-params.lsp，命令 DCLPARAM。

param_dialog : dialog {
  label = "冲压参数（DCL 实战示例）";
  : column {
    : row {
      : text { label = "材料:"; }
      : popup_list { key = "mat"; edit_width = 18; }
    }

    : row {
      : text { label = "料厚 (mm):"; }
      : edit_box {
        key = "thk";
        edit_width = 12;
        value = "1.5";
      }
      : text { label = "公差 (%):"; }
      : edit_box {
        key = "tol_text";
        edit_width = 8;
        value = "20";
      }
    }

    : boxed_radio_row {
      label = "计算方式";
      : radio_button { key = "mode_auto"; label = "自动"; value = "1"; }
      : radio_button { key = "mode_manual"; label = "手工"; }
    }

    : row {
      : text { label = "公差滑块:"; }
      : slider {
        key = "tol";
        min_value = "0";
        max_value = "100";
        value = "20";
        width = 30;
      }
    }

    : list_box {
      key = "layers";
      label = "参与计算的图层（可多选）:";
      width = 38;
      height = 5;
      multiple_select = true;
    }

    : toggle {
      key = "comp";
      label = "启用回弹补偿";
      value = "1";
    }

    : image {
      key = "preview";
      width = 40;
      height = 8;
    }

    : errtile { key = "err"; }

    : ok_cancel_help { }
  }
}
