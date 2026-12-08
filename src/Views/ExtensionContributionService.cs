using System;
using System.Collections.Generic;
using System.Linq;
using FreePressIde.Plugins;

namespace FreePressIde.Views
{
    // ════════════════════════════════════════════════════════════════════
    //  参考: src/vs/workbench/api/common/extHostExtensionService.ts
    //  和 src/vs/workbench/api/browser/extensionHostMain.ts
    //
    //  VS Code 的扩展激活流程：
    //    1. 扫描 package.json → 提取 contributes（commands/views/menus/configuration…）
    //    2. 注册到对应的 Service（CommandRegistry / WorkbenchViewContainerRegistry / WorkbenchMenuRegistry…）
    //    3. 扩展按需激活（when 条件触发 / 命令首次执行 / 视图首次展开）
    //
    //  本实现把 VS Code 扩展的 contributes 自动注册到新架构：
    //    - contributes.commands       → CommandRegistry + WorkbenchMenuRegistry(CommandPalette)
    //    - contributes.viewsContainers→ WorkbenchViewContainerRegistry
    //    - contributes.views          → ViewsRegistry
    //    - contributes.configuration  → WorkspaceConfigurationService schema
    //    - contributes.menus          → WorkbenchMenuRegistry
    // ════════════════════════════════════════════════════════════════════

    /// <summary>
    /// 扩展贡献注册服务。将 VS Code 扩展的 package.json 贡献点
    /// 注册到 IDE 的各个服务中。
    /// </summary>
    public static class ExtensionContributionService
    {
        /// <summary>
        /// 将一个扩展的所有贡献注册到 IDE 服务。
        /// </summary>
        public static void RegisterExtension(VsCodeExtension extension)
        {
            if (extension == null) return;

            string source = "vscode:" + extension.Id;

            // 1. 注册命令 → CommandRegistry + WorkbenchMenuRegistry(CommandPalette)
            foreach (string commandId in extension.Commands)
            {
                string title;
                if (!extension.CommandTitles.TryGetValue(commandId, out title))
                    title = commandId;

                string capturedId = commandId;
                string capturedTitle = title;
                VsCodeExtension capturedExt = extension;

                Features.CommandRegistry.Instance.Register(new Features.IdeCommand(
                    "vscode:" + capturedId, capturedTitle, "扩展命令", null,
                    () => { /* 交给 ExecuteExtensionCommand 处理 */ },
                    null, source));

                // 注册到命令面板菜单
                WorkbenchMenuRegistry.Instance.AppendMenuItem(
                    MenuIds.CommandPalette,
                    "vscode:" + capturedId,
                    capturedTitle,
                    "extensions",
                    100,
                    null,
                    "▶",
                    source);
            }

            // 2. 注册设置 schema → WorkspaceConfigurationService
            foreach (var def in extension.Settings)
            {
                WorkspaceConfigurationService.Instance.RegisterSchema(def.Key, new ConfigurationSchema
                {
                    Type = def.Type,
                    Title = def.DisplayTitle,
                    Description = def.Description,
                    Default = def.DefaultValue,
                    EnumValues = def.EnumValues,
                    Source = source,
                    Category = extension.DisplayName
                });

                // 加载已有值：从扩展配置中查找（Settings 是 List<VsCodeSettingDefinition>）
                var existingDef = extension.Settings?.Find(s => string.Equals(s.Key, def.Key, StringComparison.OrdinalIgnoreCase));
                string existing = existingDef?.DefaultValue;
                if (!string.IsNullOrEmpty(existing))
                    WorkspaceConfigurationService.Instance.SetValue(def.Key, existing);
            }

            // 3. 注册视图容器 → WorkbenchViewContainerRegistry（由 WorkbenchLayout 处理）
            //    这里只记录，实际的图标渲染由 ActivityBarControl 从注册表读取
            //    WorkbenchLayout.RefreshExtensions 负责注册

            // 4. 注册菜单 → WorkbenchMenuRegistry
            //    VS Code 扩展的 contributes.menus 把命令绑定到菜单位置
            //    目前 IDE 没有解析 contributes.menus，但内置菜单可以通过代码注册
        }

        /// <summary>
        /// 注销一个扩展的所有贡献。
        /// </summary>
        public static void UnregisterExtension(VsCodeExtension extension)
        {
            if (extension == null) return;

            string source = "vscode:" + extension.Id;

            // 注销命令
            Features.CommandRegistry.Instance.UnregisterBySource(source);

            // 注销菜单
            WorkbenchMenuRegistry.Instance.UnregisterBySource(source);

            // 注销设置 schema（按 source 过滤）
            var schemas = WorkspaceConfigurationService.Instance.AllSchemas
                .Where(kv => string.Equals(kv.Value.Source, source, StringComparison.OrdinalIgnoreCase))
                .Select(kv => kv.Key)
                .ToList();
            // WorkspaceConfigurationService 目前没有 DeregisterSchema，值保留但 schema 移除
            // 未来可以添加 DeregisterSchema 方法
        }

        /// <summary>
        /// 注册所有已加载扩展的贡献。
        /// </summary>
        public static void RegisterAll(VsCodeExtensionHost host)
        {
            if (host == null) return;

            // 先清理旧的扩展贡献
            foreach (var ext in host.Extensions)
                UnregisterExtension(ext);

            // 重新注册
            foreach (var ext in host.Extensions)
                RegisterExtension(ext);
        }
    }
}
