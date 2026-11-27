using BimWallData.Public;
using Newtonsoft.Json;

namespace BimWallData.V000
{
    /// <summary>
    /// 顶板斜撑切口（Propping / 斜撑固定件）位置数据。
    /// 转换器仅消费 <see cref="Points"/> 中的 X 坐标，其余坐标为记录用途。
    /// </summary>
    public class BimBracingCutoutDtoV000
    {
        [JsonProperty("pn")]
        public string? Pn { get; set; }

        [JsonProperty("points")]
        public List<PointXyzDto>? Points { get; set; }
    }
}
