using MusicPlayer.Core;

namespace MusicPlayer.App.Views
{
    // Shared Chinese compliance wording, used both in the dialog and as a permanent
    // notice line on each feature panel. No network or process work happens here.
    internal static class ComplianceNotice
    {
        internal const string Statement =
            "仅支持用户自有/已授权或公共领域/CC 授权音乐，不提供绕过 DRM 或抓取商业平台的功能。";

        internal static string TitleFor(ComplianceFeature feature)
        {
            switch (feature)
            {
                case ComplianceFeature.Online: return "在线播放合规声明";
                case ComplianceFeature.Download: return "下载合规声明";
                case ComplianceFeature.Plugin: return "插件合规声明";
                default: return "合规声明";
            }
        }

        internal static string DetailFor(ComplianceFeature feature)
        {
            switch (feature)
            {
                case ComplianceFeature.Online:
                    return "在线播放仅适用于你自己拥有版权、已获授权，或属于公共领域/CC 授权的音频直链。";
                case ComplianceFeature.Download:
                    return "下载仅适用于你自己拥有版权、已获授权，或属于公共领域/CC 授权的音频直链。";
                case ComplianceFeature.Plugin:
                    return "插件只能用于解析你自有/已授权或公共领域/CC 授权的音源，禁止用于绕过 DRM 或抓取商业平台。";
                default:
                    return Statement;
            }
        }
    }
}
