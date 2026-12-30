#pragma once
#include "../../Core/RenderBackend.h"
#include <functional>
#include <map>
#include <vector>
#include "MaterialProgramKey.h"
namespace bifrost { class DeviceResource; class DescriptorSetLayout; class PipelineLayout; class Buffer; class CommandBuffer; }
namespace bifrost::forge::detail
{
    struct ComputeKernel; struct MaterialProgramState; struct TextureState;
    struct DeviceState
    {
        std::unique_ptr<RenderBackend> backend;
        std::function<LogicalDevice&(RenderBackend&, BackendWindowData&)> createDevice;
        LogicalDevice* device = nullptr;
        Queue* graphics = nullptr;
        DescriptorSetLayout* sceneBindings = nullptr;
        void EnsureSceneLayout();
        DescriptorSetLayout* bindings = nullptr;
        PipelineLayout* layout = nullptr;
        PipelineLayout* sceneLayout = nullptr;
        PipelineLayout* sceneComputeLayout = nullptr;
        DescriptorSetLayout* computeBindings = nullptr;
        PipelineLayout* computeLayout = nullptr;
        std::map<MaterialProgramKey, std::weak_ptr<MaterialProgramState>> programs;
        std::vector<std::weak_ptr<ComputeKernel>> computeKernels;
        std::vector<Buffer*> meshBuffers;
        std::weak_ptr<TextureState> whiteTexture;
        Buffer* defaultParameters = nullptr;
        Buffer* defaultStorage = nullptr;
        void EnsureParameterDefaults();
        Buffer& AcquireMeshBuffer(size_t bytes);
        void RecycleMeshBuffer(Buffer& buffer);
        // Only for Forge-owned objects after their last pinned snapshot is gone,
        // a completed slot's private allocations, or a finished transfer.
        void DestroyRetired(DeviceResource& resource);
        ~DeviceState();
        void RequireDevice() const;
        void EnsureLayouts();
        void EnsureComputeLayouts();
        void Upload(const void* bytes, size_t size, const std::function<void(CommandBuffer&, Buffer&)>& record);
    };
}
