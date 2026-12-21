using System.Text.Json;
using CncStation.Features;
using CncStation.MomWallData;
using Microsoft.Extensions.Logging;

namespace CncStation.Plcs;

/// <summary>Offline geometry only. Always derive both faces from independent copies of the same MOM.</summary>
public sealed record MachiningViews(MomWall Front, List<Feature> FrontFeatures, MomWall Rear, List<Feature> RearFeatures)
{
    public static MachiningViews FromMom(string json)
    {
        var front = DeserializeMomWall(json);
        front.ApplyOriginTransform();
        var frontFeatures = front.Features.Where(f => FeatureSideClassifier.IsFront(f, front.Thickness)).ToList();
        var rearIds = front.Features.Where(f => !FeatureSideClassifier.IsFront(f, front.Thickness))
            .Select(f => f.Id).ToHashSet();
        var rear = DeserializeMomWall(json);
        rear.ApplyFlipAroundY();
        rear.ApplyOriginTransform();
        return new(front, frontFeatures, rear, rear.Features.Where(f => rearIds.Contains(f.Id)).ToList());
    }

    public PlcGenerationResult Generate(ILogger? logger = null) => new()
    {
        FrontGroups = WallPlcConverter.ConvertGrouped(Front, FrontFeatures, 1, logger),
        BackGroups = WallPlcConverter.ConvertGrouped(Rear, RearFeatures, 5, logger)
    };

    private static MomWall DeserializeMomWall(string jsonData)
    {
        MomWall? momWall;
        try
        {
            momWall = JsonSerializer.Deserialize<MomWall>(jsonData, SharedJsonOptions.Instance);

            if (momWall != null)
            {
                foreach (var f in momWall.Features)
                    f.RestoreFaceFromInitialSide();
            }
        }
        catch (JsonException ex)
        {
            throw new InvalidOperationException(
                $"MomJsonData 反序列化失败，可能存在数据损坏。请重新执行管线操作。\n\n详情：{ex.Message}", ex);
        }

        if (momWall == null)
            throw new InvalidOperationException("MomJsonData 反序列化失败，可能存在数据损坏。请重新执行管线操作。");

        return momWall;
    }
}
