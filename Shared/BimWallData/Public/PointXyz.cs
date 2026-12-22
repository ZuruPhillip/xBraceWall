namespace BimWallData.Public
{
    public sealed class PointXyzDto
    {
        public float X { get; set; }
        private float? _y;
        public float Y { get => _y.GetValueOrDefault(); set => _y = value; }
        // Older stud points may omit Y. Other point consumers keep their zero default.
        public float GetYOrDefault(float fallback) => _y ?? fallback;
        public float Z { get; set; }
    }
}
