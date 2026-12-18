namespace MusicPlayer.Core;

/// <summary>
/// Explicit user acknowledgement gate for online, download and plugin features.
/// </summary>
public sealed class ComplianceService : IComplianceService
{
    private readonly IConfigStore _config;
    private readonly object _gate = new object();

    public ComplianceService(IConfigStore config)
    {
        _config = config ?? throw new ArgumentNullException(nameof(config));
    }

    public bool IsAcknowledged(ComplianceFeature feature)
    {
        AcknowledgementFlags flags = _config.Load().ComplianceAcknowledged ?? new AcknowledgementFlags();
        return feature switch
        {
            ComplianceFeature.Online => flags.Online,
            ComplianceFeature.Download => flags.Download,
            ComplianceFeature.Plugin => flags.Plugin,
            _ => false
        };
    }

    public void Acknowledge(ComplianceFeature feature)
    {
        AppConfig config = _config.Load();
        config.ComplianceAcknowledged ??= new AcknowledgementFlags();
        switch (feature)
        {
            case ComplianceFeature.Online:
                config.ComplianceAcknowledged.Online = true;
                break;
            case ComplianceFeature.Download:
                config.ComplianceAcknowledged.Download = true;
                break;
            case ComplianceFeature.Plugin:
                config.ComplianceAcknowledged.Plugin = true;
                break;
        }

        _config.Save(config);
    }

    /// <summary>
    /// Chinese, user-facing gate result used by all v2 services.
    /// </summary>
    public bool IsAllowed(ComplianceFeature feature, out string message)
    {
        if (IsAcknowledged(feature))
        {
            message = string.Empty;
            return true;
        }

        message = feature switch
        {
            ComplianceFeature.Online => "在线播放需先在设置中确认合规声明。",
            ComplianceFeature.Download => "下载需先在设置中确认合规声明。",
            ComplianceFeature.Plugin => "插件功能需先在设置中确认合规声明。",
            _ => "该功能需先确认合规声明。"
        };
        return false;
    }
}
