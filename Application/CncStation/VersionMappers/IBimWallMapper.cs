using CncStation.MomWallData;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;

namespace CncStation.VersionMappers
{
    public interface IBimWallMapper
    {
        string SupportedVersion { get; }
        MomWall Map(string json);
    }
}
