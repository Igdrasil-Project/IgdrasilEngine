#include "WindowState.h"
#include "SceneUniforms.h"
#include "SceneLightingData.h"
#include "MaterialState.h"
#include "MaterialProgramState.h"
#include "ComputeProgramState.h"
#include "../../Core/Buffers/Buffer.h"
#include "../../Core/Commands/CommandBuffer.h"
#include "../../Core/Descriptors/DescriptorPool.h"
#include "../../Core/Descriptors/DescriptorSet.h"
#include <algorithm>
#include <cmath>
#include <cstring>
#include <stdexcept>
namespace bifrost::forge::detail
{
    namespace
    {
        Matrix4 InverseView(const Matrix4& matrix)
        {
            double rows[4][8]{};
            for (size_t r=0;r<4;++r) for (size_t c=0;c<4;++c) { rows[r][c]=matrix.values[c*4+r]; rows[r][c+4]=r==c ? 1 : 0; }
            for (size_t c=0;c<4;++c)
            {
                size_t pivot=c; for (size_t r=c+1;r<4;++r) if (std::abs(rows[r][c]) > std::abs(rows[pivot][c])) pivot=r;
                if (rows[pivot][c] == 0) throw std::invalid_argument("Scene camera view must be invertible.");
                if (pivot != c) for (size_t k=0;k<8;++k) std::swap(rows[pivot][k],rows[c][k]);
                const auto divisor=rows[c][c]; for (auto& value : rows[c]) value/=divisor;
                for (size_t r=0;r<4;++r) if (r != c) { const auto factor=rows[r][c]; for (size_t k=0;k<8;++k) rows[r][k]-=factor*rows[c][k]; }
            }
            Matrix4 inverse;
            for (size_t r=0;r<4;++r) for (size_t c=0;c<4;++c)
            {
                const auto value=float(rows[r][c+4]); if (!std::isfinite(value)) throw std::invalid_argument("Non-finite inverse scene camera.");
                inverse.values[c*4+r]=value;
            }
            return inverse;
        }
        void Write(Buffer& buffer, const void* data, size_t size)
        { auto& memory=buffer.getMemory(); std::memcpy(memory.Map(),data,size); memory.Flush(0,size); memory.Unmap(); }
    }
    std::vector<DescriptorSet*> WindowState::PrepareSceneBindings(const std::vector<PassRequest>& passes, const std::vector<DrawRequest>& draws)
    {
        auto& slot=slots.at(current.slot); auto& device=*owner->device;
        const auto createBuffer=[&](size_t size, BufferUsage usage) -> Buffer&
        { BufferProperties p{}; p.size=size; p.usage=usage; p.requiredMemory=MemoryProperty::HostVisible; p.preferredMemory=MemoryProperty::HostCoherent; return device.CreateBuffer(p); };
        std::vector<DescriptorSet*> result(passes.size(),nullptr);
        std::vector<const SceneLightingData*> uploaded;
        PipelineBarrierInfo host{}; host.sourceStages=PipelineStage::Host;
        host.destinationStages=PipelineStage::VertexShader|PipelineStage::FragmentShader;
        const auto barrier=[&](Buffer* buffer, AccessFlags access)
        { BufferMemoryBarrier b{}; b.buffer=buffer; b.size=buffer->getProperties().size; b.sourceAccess=AccessFlags::HostWrite; b.destinationAccess=access; host.bufferBarriers.push_back(b); };
        const SceneLightingData empty;
        for (size_t index=0;index<passes.size();++index)
        {
            const auto& pass=passes[index];
            bool needed=pass.compute && pass.compute->usesSceneResources;
            if (!pass.compute) for (size_t draw=pass.first;draw<pass.first+pass.count;++draw) needed=needed || draws.at(draw).material->program->usesSceneResources;
            if (!needed) continue;
            if (pass.compute) host.destinationStages=host.destinationStages|PipelineStage::ComputeShader;
            const auto* key=pass.lighting.get(); const auto& lighting=key ? *key : empty;
            auto found=std::find(uploaded.begin(),uploaded.end(),key); const auto lightIndex=size_t(found-uploaded.begin());
            if (found == uploaded.end())
            {
                uploaded.push_back(key);
                if (slot.sceneLights.size() <= lightIndex) slot.sceneLights.resize(lightIndex+1);
                auto& resource=slot.sceneLights[lightIndex];
                const auto required=(std::max)(size_t(1),lighting.lights.size())*sizeof(LightData);
                if (!resource.buffer || resource.buffer->getProperties().size < required)
                {
                    size_t capacity=8*sizeof(LightData); while (capacity < required) capacity*=2;
                    capacity=(std::min)(capacity,size_t(device.getParent()->getProperties().limits.maxStorageBufferRange));
                    auto* replacement=&createBuffer(capacity,BufferUsage::Storage);
                    if (resource.buffer) resource.retired.push_back(resource.buffer);
                    resource.buffer=replacement;
                }
                const LightData dummy{};
                Write(*resource.buffer,lighting.lights.empty() ? &dummy : lighting.lights.data(),required);
                barrier(resource.buffer,AccessFlags::ShaderRead);
            }
            if (slot.scenePasses.size() <= index) slot.scenePasses.resize(index+1);
            auto& resource=slot.scenePasses[index];
            if (!resource.uniform) resource.uniform=&createBuffer(sizeof(SceneUniforms),BufferUsage::Uniform);
            if (!resource.pool)
            {
                DescriptorPoolProperties p{}; p.maxSets=1; p.sizes={{DescriptorType::StorageBuffer,1},{DescriptorType::UniformBuffer,1}};
                resource.pool=&device.CreateDescriptorPool(p);
            }
            if (!resource.set) resource.set=&resource.pool->Allocate(*owner->sceneBindings);
            SceneUniforms data{}; data.inverseView=InverseView(pass.view.view); data.ambient=lighting.ambient; data.lightCount=uint32_t(lighting.lights.size());
            data.time = pass.view.shaderTime.value_or(frameTime);
            data.deltaTime = frameDeltaTime;
            data.frameIndex = shaderFrameIndex;
            const auto& inverse=data.inverseView.values;
            if (inverse[15] == 0) throw std::invalid_argument("Scene camera position must be finite.");
            data.cameraPosition={inverse[12]/inverse[15],inverse[13]/inverse[15],inverse[14]/inverse[15],0};
            for (auto v : data.cameraPosition) if (!std::isfinite(v)) throw std::invalid_argument("Scene camera position must be finite.");
            Write(*resource.uniform,&data,sizeof(data)); barrier(resource.uniform,AccessFlags::UniformRead);
            const auto* lightBuffer=slot.sceneLights[lightIndex].buffer;
            DescriptorWrite lights{}; lights.binding=0; lights.buffers={{const_cast<Buffer*>(lightBuffer),0,lightBuffer->getProperties().size}};
            DescriptorWrite scene{}; scene.binding=1; scene.buffers={{resource.uniform,0,sizeof(data)}};
            resource.set->Update({lights,scene}); result[index]=resource.set;
        }
        if (!host.bufferBarriers.empty()) current.commands->PipelineBarrier(host);
        return result;
    }
}
