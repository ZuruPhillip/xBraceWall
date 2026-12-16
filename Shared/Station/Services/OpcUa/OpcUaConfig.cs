namespace Station.Services.OpcUa;

/// <summary>
/// OPC UA 连接配置模型，对应当前工站的 opc_server 记录
/// </summary>
public class OpcUaConfig
{
    /// <summary>PLC 设备 IP 地址</summary>
    public string IpAddress { get; set; } = "192.168.95.182";

    /// <summary>OPC UA 端口，默认 4840</summary>
    public int Port { get; set; } = 4840;

    /// <summary>初始重连间隔（毫秒）</summary>
    public int ReconnectIntervalMs { get; set; } = 1000;

    /// <summary>最大重连间隔（毫秒）</summary>
    public int MaxReconnectIntervalMs { get; set; } = 30000;

    /// <summary>会话超时时间（毫秒）</summary>
    public int SessionTimeoutMs { get; set; } = 30000;

    /// <summary>KeepAlive 间隔（毫秒）</summary>
    public int KeepAliveIntervalMs { get; set; } = 5000;

    /// <summary>安全策略</summary>
    public string SecurityPolicy { get; set; } = "None";

    /// <summary>是否启动时自动连接</summary>
    public bool AutoConnect { get; set; }

    /// <summary>订阅发布间隔（毫秒）</summary>
    public int PublishingIntervalMs { get; set; } = 1000;

    /// <summary>采样间隔（毫秒）</summary>
    public int SamplingIntervalMs { get; set; } = 500;

    /// <summary>通知节流间隔（毫秒）</summary>
    public int NotifyThrottleMs { get; set; } = 200;

    /// <summary>是否接受未信任的证书</summary>
    public bool AcceptUntrustedCertificates { get; set; }

    /// <summary>
    /// 创建独立的编辑副本
    /// </summary>
    public OpcUaConfig Copy() => (OpcUaConfig)MemberwiseClone();

    /// <summary>获取 OPC UA 连接 URL</summary>
    public string GetEndpointUrl()
    {
        return $"opc.tcp://{IpAddress}:{Port}";
    }
}
