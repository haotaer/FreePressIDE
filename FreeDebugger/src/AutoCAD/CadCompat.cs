using FreePress.Debugger.Core;

namespace FreePress.Debugger.AutoCAD
{
    /// <summary>
    /// 三家 CAD 的 CommandFlags 差异：AutoCAD 有 NoUndoMarker，
    /// 中望/浩辰的枚举里没有；统一走这里，避免平台项目编译不过。
    /// </summary>
    internal static class CadCompat
    {
#if CAD_ZWCAD || CAD_GSTARCAD
        public const CommandFlags NoUndoMarker = (CommandFlags)0;
#else
        public const CommandFlags NoUndoMarker = CommandFlags.NoUndoMarker;
#endif
    }
}
