using BimWallData.Public;
using Newtonsoft.Json;

namespace BimWallData.V002
{
    /// <summary>
    /// 定位孔数据（结构与 <see cref="BimStudDtoV002"/> 保持一致：pn / holeDiameter / points）
    /// </summary>
    public class BimPositioningHoleDtoV002
    {
        [JsonProperty("holeDiameter")]
        public float HoleDiameter { get; set; }

        [JsonProperty("pn")]
        public string? Pn { get; set; }

        [JsonProperty("points")]
        public List<PointXyzDto>? Points { get; set; }
    }
}
