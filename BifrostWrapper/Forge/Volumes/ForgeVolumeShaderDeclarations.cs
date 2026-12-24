using IgdrasilEngine.Engine.Bifrost.Primitives.Shaders;

namespace IgdrasilEngine.Engine.Bifrost.Forge;

internal static class ForgeVolumeShaderDeclarations
{
    internal const int IntervalCapacity = 4;
    internal const string DescriptorProperty = "VolumeDescriptors";
    internal const string DepthEncodingProperty = "VolumeDepthEncoding";
    internal static string IntervalProperty(int layer) => $"VolumeIntervals{layer}";

    internal static bool UsesIntervals(IShaderDefinitionSource definition) =>
        definition.Properties.Any(property => property.Name == DescriptorProperty);

    internal static void Validate(IShaderDefinitionSource definition)
    {
        if (!UsesIntervals(definition)) return;
        for (var layer = 0; layer <= IntervalCapacity; layer++)
            Require(IntervalProperty(layer), ShaderPropertyType.UIntTexture2D);
        Require(DescriptorProperty, ShaderPropertyType.UIntTexture2D);
        Require(DepthEncodingProperty, ShaderPropertyType.UInt);

        void Require(string name, ShaderPropertyType type)
        {
            if (!definition.Properties.Any(property => property.Name == name && property.Type == type))
                throw new FormatException($"Rune volume input requires the property '{type} {name}'.");
        }
    }

    internal const string RaySource = """
        struct RuneVolumeRay { float3 Origin; float3 Direction; };

        float3 _RuneVolumeViewRay(uint2 pixel)
        {
            float2 uv = (float2(pixel) + 0.5) / float2(RuneDepthSize());
            float4 p = mul(RuneInverseProjection, float4(uv * 2 - 1, 0, 1));
            return p.xyz / -p.z;
        }

        RuneVolumeRay RuneGetVolumeRay(uint2 pixel)
        {
            RuneVolumeRay ray;
            if (VolumeRayProjection == 1u)
            {
                float2 uv = (VolumeRayMapping.zw + float2(pixel) * VolumeRayStride + .5) / VolumeRayMapping.xy;
                float phi = (uv.x - .5) * 6.28318530718;
                float y = 1 - 2 * uv.y;
                float r = sqrt(max(0, 1 - y*y));
                ray.Origin = VolumeRayOrigin;
                ray.Direction = float3(r*cos(phi), y, r*sin(phi));
                return ray;
            }
            ray.Origin = RuneCameraPosition;
            ray.Direction = normalize(mul((float3x3)RuneInverseView, _RuneVolumeViewRay(pixel)));
            return ray;
        }
        """;

    internal const string DepthSource = """
        float _RuneVolumeOpaqueDistance(uint2 pixel, uint encoding)
        {
            float depth = RuneDepth.Load(int3(pixel, 0)).r;
            if (depth >= 1) return asfloat(0x7f800000u);
            if (VolumeRayProjection == 1u) return depth / (1 - depth);
            float3 viewRay = _RuneVolumeViewRay(pixel);
            float viewDepth = encoding == 1
                ? depth / (1 - depth)
                : rcp(RuneInverseProjection[3][2] * depth + RuneInverseProjection[3][3]);
            return viewDepth * length(mul((float3x3)RuneInverseView, viewRay));
        }
        """;

    internal const string IntervalSource = """
        static const uint RuneVolumeIntervalCapacity = 4;
        struct RuneVolumeInterval
        {
            float EntryDistance;
            float ExitDistance;
            uint VolumeID;
            uint DescriptorIndex;
        };
        struct RuneVolumeDescriptor
        {
            uint VolumeID;
            uint Shape;
            uint MediumImplementationID;
            uint MediumInstanceIndex;
            uint MediumType;            // Legacy alias.
            uint MediumParametersIndex; // Legacy alias.
            float4x4 LocalToWorld;
            float4x4 WorldToLocal;
            float3 BoundsCenter;
            float BoundsRadius;
            float3 HalfExtents;
        };

        uint4 _RuneLoadVolumeInterval(uint2 pixel, uint index)
        {
            int3 address = int3(pixel, 0);
            switch (index)
            {
                case 0: return VolumeIntervals0.Load(address);
                case 1: return VolumeIntervals1.Load(address);
                case 2: return VolumeIntervals2.Load(address);
                case 3: return VolumeIntervals3.Load(address);
                default: return uint4(0);
            }
        }

        uint RuneGetVolumeIntervalCount(uint2 pixel)
        {
            if (_RuneLoadVolumeInterval(pixel, 0).z == 0) return 0;
            if (_RuneLoadVolumeInterval(pixel, 1).z == 0) return 1;
            if (_RuneLoadVolumeInterval(pixel, 2).z == 0) return 2;
            if (_RuneLoadVolumeInterval(pixel, 3).z == 0) return 3;
            return RuneVolumeIntervalCapacity;
        }

        bool RuneVolumeOverflowed(uint2 pixel) { return VolumeIntervals4.Load(int3(pixel, 0)).z != 0; }

        RuneVolumeInterval RuneGetVolumeInterval(uint2 pixel, uint index)
        {
            uint4 data = _RuneLoadVolumeInterval(pixel, index);
            RuneVolumeInterval record;
            record.EntryDistance = asfloat(data.x);
            record.ExitDistance = asfloat(data.y);
            record.VolumeID = data.z;
            record.DescriptorIndex = data.w;
            return record;
        }

        float4 _RuneLoadVolumeDescriptorRow(uint column, uint descriptorIndex)
        {
            return asfloat(VolumeDescriptors.Load(int3(column, descriptorIndex, 0)));
        }

        uint RuneGetVolumeDescriptorCount()
        {
            uint tableWidth, tableHeight;
            VolumeDescriptors.GetDimensions(tableWidth, tableHeight);
            if (tableWidth < 10u || tableHeight < 2u) return 0u;
            return min(VolumeDescriptors.Load(int3(0, tableHeight - 1u, 0)).x, tableHeight - 1u);
        }

        RuneVolumeDescriptor RuneGetVolumeDescriptor(uint descriptorIndex)
        {
            if (descriptorIndex >= RuneGetVolumeDescriptorCount()) return (RuneVolumeDescriptor)0;
            RuneVolumeDescriptor record;
            record.LocalToWorld = float4x4(_RuneLoadVolumeDescriptorRow(0, descriptorIndex),
                _RuneLoadVolumeDescriptorRow(1, descriptorIndex), _RuneLoadVolumeDescriptorRow(2, descriptorIndex),
                _RuneLoadVolumeDescriptorRow(3, descriptorIndex));
            record.WorldToLocal = float4x4(_RuneLoadVolumeDescriptorRow(4, descriptorIndex),
                _RuneLoadVolumeDescriptorRow(5, descriptorIndex), _RuneLoadVolumeDescriptorRow(6, descriptorIndex),
                _RuneLoadVolumeDescriptorRow(7, descriptorIndex));
            float4 bound = _RuneLoadVolumeDescriptorRow(8, descriptorIndex);
            record.BoundsRadius = bound.w;
            record.BoundsCenter = bound.w > 0 ? bound.xyz : float3(0);
            record.HalfExtents = bound.w > 0 ? bound.www : bound.xyz;
            uint4 data = VolumeDescriptors.Load(int3(9, descriptorIndex, 0));
            record.VolumeID = data.x;
            record.Shape = data.y;
            record.MediumImplementationID = data.z;
            record.MediumInstanceIndex = data.w;
            record.MediumType = data.z;
            record.MediumParametersIndex = data.w;
            return record;
        }

        float RuneGetOpaqueDistance(uint2 pixel) { return _RuneVolumeOpaqueDistance(pixel, VolumeDepthEncoding); }
        """;
}
