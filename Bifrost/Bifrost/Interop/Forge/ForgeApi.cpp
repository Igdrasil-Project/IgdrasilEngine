#define BIFROST_FORGE_EXPORTS
#include "ForgeApi.h"
#include "../../Forge/Detail/FrameTimings.h"
#include "ForgeHandleEntry.h"
#include "../../Vulkan/Forge/VulkanForgeBootstrap.h"
#include "../../Vulkan/PhysicalDevices/VulkanPhysicalDevice.h"
#include <atomic>
#include <mutex>
#include <vector>
#include <unordered_map>
#include <cstring>
#include <cstdio>
#include <stdexcept>
static_assert(sizeof(BFForgeGpuProfile) == 32 && sizeof(BFForgeGpuPass) == 32,"GPU profiling ABI layout mismatch");
static_assert(sizeof(BFForgeStencilFace) == 28 && sizeof(BFForgeDepthStencil) == 88 && sizeof(BFForgePassOptions) == 32, "Forge ABI layout mismatch");
namespace
{
    using namespace bifrost;
    std::mutex handlesMutex;
    std::unordered_map<uint64_t, std::shared_ptr<interop::ForgeHandleEntry>> handles;
    using ReleaseQueue = std::vector<std::shared_ptr<interop::ForgeHandleEntry>>;
    std::unordered_map<std::thread::id, ReleaseQueue> pendingReleases;
    // Only a fast-path hint. All registry and queue mutations use handlesMutex.
    std::atomic<bool> hasReleases{false};
    uint64_t nextHandle = 1;
    thread_local char lastError[2048]{};
    void Require(bool condition, const char* message) { if (!condition) throw std::invalid_argument(message); }
    void Drain()
    {
        if (!hasReleases.load(std::memory_order_acquire)) return;
        ReleaseQueue released;
        {
            std::lock_guard<std::mutex> lock(handlesMutex);
            auto it = pendingReleases.find(std::this_thread::get_id());
            if (it == pendingReleases.end()) return;
            released.swap(it->second);
            pendingReleases.erase(it);
            hasReleases.store(!pendingReleases.empty(), std::memory_order_release);
        } // Run destructors on the owner thread, outside the registry lock.
    }
    template<class T> uint64_t Put(std::shared_ptr<T> object)
    {
        auto entry = std::make_shared<interop::ForgeHandleEntry>(); entry->value = std::move(object);
        std::lock_guard<std::mutex> lock(handlesMutex);
        if (nextHandle == INT64_MAX) throw std::overflow_error("Forge handle space exhausted.");
        const auto id = nextHandle++; handles.emplace(id, std::move(entry)); return id;
    }
    template<class T> std::shared_ptr<T> Get(uint64_t id)
    {
        std::lock_guard<std::mutex> lock(handlesMutex);
        auto it = handles.find(id);
        Require(it != handles.end(), "Forge handle is invalid or released.");
        Require(it->second->thread == std::this_thread::get_id(), "Forge handles must be used on their creating thread.");
        auto* value = std::get_if<std::shared_ptr<T>>(&it->second->value);
        Require(value != nullptr, "Wrong Forge handle type."); return *value;
    }
    template<class Action> int32_t Guard(Action action) noexcept
    {
        lastError[0] = 0;
        try { Drain(); action(); return 0; }
        catch (const std::exception& e) { std::snprintf(lastError, sizeof(lastError), "%s", e.what()); }
        catch (...) { std::snprintf(lastError, sizeof(lastError), "%s", "Unknown native Forge failure."); }
        return 1;
    }
    template<class Action> int32_t Result(uint64_t* result, Action action) noexcept
    { if (result) *result = 0; return Guard([&] { Require(result != nullptr,"Missing Forge result pointer."); *result = action(); }); }
    forge::Matrix4 Matrix(const float* data)
    { Require(data != nullptr,"Missing matrix."); forge::Matrix4 result; std::memcpy(result.values.data(),data,64); return result; }
    std::array<float,4> Color(const float* data)
    { Require(data != nullptr,"Missing color."); std::array<float,4> result; std::memcpy(result.data(),data,16); return result; }
}
extern "C"
{
    uint32_t bfForgeAbiVersion() { return 1; }
    const char* bfForgeLastError() { return lastError; }
    int32_t bfForgeGetDeviceInteropInfo(uint64_t context, uint8_t* deviceUuid, uint8_t* driverUuid, uint32_t* flags)
    {
        if (deviceUuid) std::memset(deviceUuid, 0, 16);
        if (driverUuid) std::memset(driverUuid, 0, 16);
        if (flags) *flags = 0;
        return Guard([&]
        {
            Require(deviceUuid && driverUuid && flags, "Missing interop identity output.");
            const auto& physical = dynamic_cast<const vulkan::VulkanPhysicalDevice&>(Get<forge::RenderContext>(context)->GetPhysicalDevice());
            const auto properties = physical.getInternal().getProperties2<vk::PhysicalDeviceProperties2, vk::PhysicalDeviceIDProperties>();
            const auto& identity = properties.get<vk::PhysicalDeviceIDProperties>();
            std::memcpy(deviceUuid, identity.deviceUUID.data(), 16);
            std::memcpy(driverUuid, identity.driverUUID.data(), 16);
#ifdef _WIN32
            constexpr auto memoryHandle = vk::ExternalMemoryHandleTypeFlagBits::eOpaqueWin32;
            constexpr auto semaphoreHandle = vk::ExternalSemaphoreHandleTypeFlagBits::eOpaqueWin32;
            const char* memoryExtension = "VK_KHR_external_memory_win32";
            const char* semaphoreExtension = "VK_KHR_external_semaphore_win32";
#else
            constexpr auto memoryHandle = vk::ExternalMemoryHandleTypeFlagBits::eOpaqueFd;
            constexpr auto semaphoreHandle = vk::ExternalSemaphoreHandleTypeFlagBits::eOpaqueFd;
            const char* memoryExtension = "VK_KHR_external_memory_fd";
            const char* semaphoreExtension = "VK_KHR_external_semaphore_fd";
#endif
            if (physical.HasExtension(semaphoreExtension))
            {
                vk::PhysicalDeviceExternalSemaphoreInfo info{};
                info.handleType = semaphoreHandle;
                const auto result = physical.getInternal().getExternalSemaphoreProperties(info);
                if ((result.externalSemaphoreFeatures & vk::ExternalSemaphoreFeatureFlagBits::eExportable) &&
                    (result.compatibleHandleTypes & semaphoreHandle)) *flags |= 2;
            }
            if (physical.HasExtension(memoryExtension))
            {
                vk::PhysicalDeviceExternalImageFormatInfo external{};
                external.handleType = memoryHandle;
                vk::PhysicalDeviceImageFormatInfo2 info{};
                info.pNext = &external;
                info.format = vk::Format::eR8G8B8A8Unorm;
                info.type = vk::ImageType::e2D;
                info.tiling = vk::ImageTiling::eOptimal;
                info.usage = vk::ImageUsageFlagBits::eSampled | vk::ImageUsageFlagBits::eStorage;
                try
                {
                    const auto result = physical.getInternal().getImageFormatProperties2<vk::ImageFormatProperties2, vk::ExternalImageFormatProperties>(info);
                    const auto& memory = result.get<vk::ExternalImageFormatProperties>().externalMemoryProperties;
                    if ((memory.externalMemoryFeatures & vk::ExternalMemoryFeatureFlagBits::eExportable) &&
                        (memory.compatibleHandleTypes & memoryHandle)) *flags |= 1;
                }
                catch (const vk::SystemError& error)
                { if (error.code().value() != int(vk::Result::eErrorFormatNotSupported)) throw; }
            }
        });
    }
    void bfForgeRelease(uint64_t id)
    {
        try
        {
            std::shared_ptr<interop::ForgeHandleEntry> released;
            {
                std::lock_guard<std::mutex> lock(handlesMutex); auto it = handles.find(id); if (it == handles.end()) return;
                const auto owner = it->second->thread;
                if (owner != std::this_thread::get_id())
                {
                    // Invalidate immediately. Duplicate releases cannot enqueue a second copy.
                    pendingReleases[owner].push_back(std::move(it->second));
                    handles.erase(it);
                    hasReleases.store(true, std::memory_order_release);
                    return;
                }
                released = std::move(it->second); handles.erase(it);
            }
            if (released) Drain();
        }
        catch (...) { /* SafeHandle finalization must not throw across the ABI. */ }
    }
    int32_t bfForgeDrainReleases() { return Guard([] {}); }
    int32_t bfForgeCreateContextWithDevice(uint32_t backend, int32_t validation, const char* deviceName, uint64_t* result)
    {
        return Result(result,[&]
        {
            Require(backend == 1,"This Forge build supports the Vulkan backend (1).");
            Require(deviceName && *deviceName,"A nonempty GPU name is required.");
            const std::string name(deviceName);
            return Put(std::make_shared<forge::RenderContext>(vulkan::CreateForgeBackend(validation != 0),
                [name](RenderBackend& renderBackend, BackendWindowData& window) -> LogicalDevice&
                { return vulkan::CreateForgeDeviceWithName(renderBackend, window, name); }));
        });
    }
    int32_t bfForgeCreateContext(uint32_t backend, int32_t validation, uint64_t* result)
    {
        return Result(result,[&]
        {
            Require(backend == 1,"This Forge build supports the Vulkan backend (1).");
            return Put(std::make_shared<forge::RenderContext>(vulkan::CreateForgeBackend(validation != 0),vulkan::CreateForgeDevice));
        });
    }
    int32_t bfForgeOpenWindow(uint64_t context, const char* title, uint32_t width, uint32_t height, uint32_t slots, int32_t resizable, int32_t vsync, uint64_t* result)
    {
        return bfForgeOpenWindowWithPresentMode(context,title,width,height,slots,resizable,vsync,-1,result);
    }
    int32_t bfForgeOpenWindowWithPresentMode(uint64_t context, const char* title, uint32_t width, uint32_t height, uint32_t slots, int32_t resizable, int32_t vsync, int32_t presentMode, uint64_t* result)
    {
        return bfForgeOpenWindowConfigured(context,title,width,height,slots,resizable,vsync,presentMode,3,result);
    }
    int32_t bfForgeOpenWindowConfigured(uint64_t context, const char* title, uint32_t width, uint32_t height, uint32_t slots, int32_t resizable, int32_t vsync, int32_t presentMode, uint32_t preferredImageCount, uint64_t* result)
    { return bfForgeOpenWindowAppearance(context,title,width,height,slots,resizable,vsync,presentMode,preferredImageCount,0,1,0,100,100,0,60,result); }
    int32_t bfForgeOpenWindowAppearance(uint64_t context, const char* title, uint32_t width, uint32_t height, uint32_t slots, int32_t resizable, int32_t vsync, int32_t presentMode, uint32_t preferredImageCount, int32_t mode, int32_t border, int32_t state, int32_t x, int32_t y, int32_t monitorIndex, int32_t refreshRate, uint64_t* result)
    {
        return Result(result,[&]
        {
            Require(title != nullptr,"Missing window title."); forge::WindowOptions p;
            p.title = title; p.width = width; p.height = height; p.framesInFlight = slots; p.resizable = resizable != 0; p.verticalSync = vsync != 0;
            Require(presentMode >= -1 && presentMode <= 3,"Invalid explicit present mode.");
            if (presentMode >= 0) p.presentMode = static_cast<PresentMode>(presentMode);
            p.preferredImageCount = preferredImageCount;
            Require(mode >= 0 && mode <= 1 && border >= 0 && border <= 2 && state >= 0 && state <= 2 && monitorIndex >= 0 && refreshRate > 0,"Invalid window appearance.");
            p.mode = static_cast<WindowMode>(mode); p.border = static_cast<WindowBorder>(border); p.state = static_cast<bifrost::WindowState>(state); p.x = x; p.y = y; p.monitorIndex = monitorIndex; p.refreshRate = refreshRate;
            return Put(std::make_shared<forge::RenderWindow>(Get<forge::RenderContext>(context)->OpenWindow(p)));
        });
    }
    int32_t bfForgeUpdateWindow(uint64_t window, int32_t* open)
    { if (open) *open = 0; return Guard([&] { Require(open != nullptr,"Missing result pointer."); *open = Get<forge::RenderWindow>(window)->Update() ? 1 : 0; }); }
    int32_t bfForgeSetCursorCaptured(uint64_t window, int32_t captured)
    { return Guard([&] { Get<forge::RenderWindow>(window)->SetCursorCaptured(captured != 0); }); }
    int32_t bfForgeGetCursorCaptured(uint64_t window, int32_t* captured)
    { if (captured) *captured = 0; return Guard([&] { Require(captured != nullptr, "Missing cursor capture result."); *captured = Get<forge::RenderWindow>(window)->IsCursorCaptured() ? 1 : 0; }); }
    int32_t bfForgeCloseWindow(uint64_t window) { return Guard([&] { Get<forge::RenderWindow>(window)->Close(); }); }
    int32_t bfForgeGetWindowClientSize(uint64_t window, int32_t* width, int32_t* height)
    { return Guard([&] { Require(width && height, "Missing client size output."); Get<forge::RenderWindow>(window)->GetClientSize(*width, *height); }); }
    int32_t bfForgeResizeWindow(uint64_t window, uint32_t width, uint32_t height) { return Guard([&] { Get<forge::RenderWindow>(window)->SetSize(width,height); }); }
    int32_t bfForgeMinimizeWindow(uint64_t window, int32_t minimized) { return Guard([&] { Get<forge::RenderWindow>(window)->SetMinimized(minimized != 0); }); }
    int32_t bfForgeDrainWindowInput(uint64_t window, void* events, uint32_t capacity, uint32_t* count)
    { if (count) *count = 0; return Guard([&] { Require(count != nullptr, "Missing input event count."); Require(!capacity || events != nullptr, "Missing input event buffer."); *count = Get<forge::RenderWindow>(window)->DrainInput(static_cast<forge::detail::InputEvent*>(events), capacity); }); }
    int32_t bfForgeSetSceneLighting(uint64_t frame, const void* lights, uint32_t count, const float* ambient)
    {
        return Guard([&] {
            Require(ambient && (count == 0 || lights) && count <= 65536,"Invalid scene light input/count.");
            std::vector<forge::LightData> values(count);
            if (count) std::memcpy(values.data(),lights,size_t(count)*sizeof(forge::LightData));
            std::array<float,4> environment; std::memcpy(environment.data(),ambient,sizeof(environment));
            Get<forge::Frame>(frame)->SetLighting(std::move(values),environment);
        });
    }
    int32_t bfForgeGpuProfilingSupport(uint64_t window, double* period, uint32_t* bits)
    { return Guard([&] { Require(period && bits,"Missing timestamp capability output."); auto support = Get<forge::RenderWindow>(window)->GpuTimestampSupport(); *period=support.periodNanoseconds; *bits=support.validBits; }); }
    int32_t bfForgeSetGpuProfiling(uint64_t window, int32_t enabled)
    { return Guard([&] { Require(enabled == 0 || enabled == 1,"Invalid profiling toggle."); Get<forge::RenderWindow>(window)->SetGpuProfiling(enabled != 0); }); }
    int32_t bfForgeBeginGpuSection(uint64_t frame, const char* name)
    { return Guard([&] { Require(name != nullptr,"Missing GPU pass label."); Get<forge::Frame>(frame)->BeginGpuSection(name); }); }
    int32_t bfForgeEndGpuSection(uint64_t frame)
    { return Guard([&] { Get<forge::Frame>(frame)->EndGpuSection(); }); }
    int32_t bfForgeLabelGpuPass(uint64_t frame, const char* name)
    { return Guard([&] { Require(name != nullptr,"Missing GPU pass label."); Get<forge::Frame>(frame)->LabelGpuPass(name); }); }
    int32_t bfForgePeekGpuProfile(uint64_t window, BFForgeGpuProfile* header, int32_t* ready)
    {
        return Guard([&] {
            Require(header && ready,"Missing GPU profile output."); *header = {}; *ready = 0;
            uint64_t dropped = 0; const auto* profile = Get<forge::RenderWindow>(window)->PeekGpuProfile(dropped);
            if (!profile) return;
            uint32_t bytes = 0; for (const auto& pass : profile->passes) bytes += uint32_t(pass.name.size());
            *header = {profile->serial,profile->milliseconds,dropped,uint32_t(profile->passes.size()),bytes}; *ready = 1;
        });
    }
    int32_t bfForgeReadGpuProfile(uint64_t window, uint64_t serial, BFForgeGpuPass* passes, uint32_t capacity, uint8_t* labels, uint32_t labelCapacity)
    {
        return Guard([&] {
            auto source = Get<forge::RenderWindow>(window);
            // Deliberately do not poll again between Peek and Read: no pending capture may evict the peeked snapshot.
            uint64_t unused = 0;
            const auto* profile = source->PeekGpuProfile(unused,false);
            Require(profile && profile->serial == serial,"GPU profile is no longer available.");
            uint32_t bytes = 0; for (const auto& pass : profile->passes) bytes += uint32_t(pass.name.size());
            Require(capacity >= profile->passes.size() && labelCapacity >= bytes && passes && (bytes == 0 || labels),"GPU profile output buffer too small.");
            uint32_t index = 0, offset = 0;
            for (const auto& pass : profile->passes)
            {
                const auto length = uint32_t(pass.name.size());
                passes[index] = {pass.milliseconds,index,pass.kind,pass.width,pass.height,offset,length};
                if (length) std::memcpy(labels+offset,pass.name.data(),length);
                offset += length; ++index;
            }
            source->ConsumeGpuProfile(serial);
        });
    }
    int32_t bfForgeFrameSize(uint64_t frame, uint32_t* width, uint32_t* height)
    {
        return Guard([&] { Require(width && height,"Missing frame dimensions."); auto size = Get<forge::Frame>(frame)->Size(); *width=size[0]; *height=size[1]; });
    }
    int32_t bfForgeBeginFrame(uint64_t window, uint64_t* result)
    {
        return Result(result,[&]() -> uint64_t
        {
            auto frame = Get<forge::RenderWindow>(window)->BeginFrame();
            return frame ? Put(std::make_shared<forge::Frame>(std::move(frame))) : 0;
        });
    }
    int32_t bfForgeCreateMesh(uint64_t context, const void* vertices, uint64_t vertexCount, const uint32_t* indices, uint64_t indexCount, uint64_t* result)
    {
        return Result(result,[&]
        {
            Require(vertices && indices && vertexCount && indexCount && vertexCount <= UINT32_MAX && indexCount <= UINT32_MAX &&
                vertexCount <= SIZE_MAX / sizeof(forge::Vertex) && indexCount <= SIZE_MAX / sizeof(uint32_t),"Invalid mesh memory or counts.");
            forge::MeshData data; const auto* v = static_cast<const forge::Vertex*>(vertices);
            data.vertices.assign(v,v+size_t(vertexCount)); data.indices.assign(indices,indices+size_t(indexCount));
            return Put(std::make_shared<forge::Mesh>(Get<forge::RenderContext>(context)->CreateMesh(data)));
        });
    }
    int32_t bfForgeCreateInstanceBuffer(uint64_t context, const void* instances, uint64_t count, uint64_t* result)
    {
        return Result(result,[&] { Require(instances && count && count <= UINT32_MAX && count <= SIZE_MAX / sizeof(forge::InstanceData),"Invalid instance data.");
            // Managed callers do not guarantee alignas(16) for the input address.
            std::vector<forge::InstanceData> data(static_cast<size_t>(count));
            for (size_t i = 0; i < size_t(count); ++i) std::memcpy(&data[i],static_cast<const uint8_t*>(instances)+i*96,96);
            return Put(std::make_shared<forge::InstanceBuffer>(Get<forge::RenderContext>(context)->CreateInstanceBuffer(data))); });
    }
    int32_t bfForgeCreateInstanceBufferWithIds(uint64_t context, const void* instances, const uint32_t* ids, uint64_t count, uint64_t* result)
    {
        return Result(result,[&] {
            Require(instances && ids && count && count <= UINT32_MAX && count <= SIZE_MAX / sizeof(forge::InstanceData),"Invalid instance data.");
            std::vector<forge::InstanceData> data(static_cast<size_t>(count));
            for (size_t i = 0; i < size_t(count); ++i) { std::memcpy(&data[i],static_cast<const uint8_t*>(instances)+i*96,96); data[i].identity[0] = ids[i]; }
            return Put(std::make_shared<forge::InstanceBuffer>(Get<forge::RenderContext>(context)->CreateInstanceBuffer(data)));
        });
    }
    int32_t bfForgeCreateTexture(uint64_t context, uint32_t width, uint32_t height, int32_t srgb, const uint8_t* pixels, uint64_t length, uint64_t* result)
    {
        return Result(result,[&]
        {
            Require(pixels && width && height && uint64_t(width)*height <= SIZE_MAX/4 && uint64_t(width)*height*4 == length,"Invalid RGBA8 texture memory or size.");
            forge::TextureData data; data.width = width; data.height = height; data.srgb = srgb != 0; data.rgba.assign(pixels,pixels+size_t(length));
            return Put(std::make_shared<forge::Texture>(Get<forge::RenderContext>(context)->CreateTexture(data)));
        });
    }
    int32_t bfForgeCreateLayeredTexture(uint64_t context, uint32_t width, uint32_t height, uint32_t depth, uint32_t kind,
        int32_t srgb, const uint8_t* pixels, uint64_t length, uint64_t* result)
    {
        return Result(result,[&]
        {
            const bool cube = kind == 2;
            const auto slices = cube ? 6u : depth;
            Require((kind == 1 || cube) && pixels && width && height && depth &&
                (!cube || (width == height && depth == 1)) &&
                uint64_t(width)*height <= SIZE_MAX/4/slices && uint64_t(width)*height*slices*4 == length,
                "Invalid RGBA8 volume or cube texture memory or size.");
            forge::TextureData data;
            data.width = width; data.height = height; data.depth = depth; data.srgb = srgb != 0;
            data.volume = kind == 1; data.cube = cube;
            data.rgba.assign(pixels, pixels + size_t(length));
            return Put(std::make_shared<forge::Texture>(Get<forge::RenderContext>(context)->CreateTexture(data)));
        });
    }

    int32_t bfForgeUpdateTexture(uint64_t texture, uint32_t width, uint32_t height, int32_t srgb, const uint8_t* pixels, uint64_t length)
    {
        return Guard([&]
        {
            Require(pixels && width && height && uint64_t(width)*height <= SIZE_MAX/4 && uint64_t(width)*height*4 == length,
                "Invalid RGBA8 texture memory or size.");
            forge::TextureData data; data.width = width; data.height = height; data.srgb = srgb != 0;
            data.rgba.assign(pixels,pixels+size_t(length));
            Get<forge::Texture>(texture)->Update(data);
        });
    }
    int32_t bfForgeCreateMaterial(uint64_t context, const char* vf, const uint8_t* vc, uint64_t vl, const char* ff, const uint8_t* fc, uint64_t fl, uint64_t* result)
    {
        return bfForgeCreateMaterialConfigured(context, vf, vc, vl, ff, fc, fl, 1, 1, 0, 0, result);
    }
    int32_t bfForgeCreateMaterialConfigured(uint64_t context, const char* vf, const uint8_t* vc, uint64_t vl, const char* ff, const uint8_t* fc, uint64_t fl,
        int32_t depthTest, int32_t depthWrite, int32_t premultipliedAlphaBlend, int32_t instanced, uint64_t* result)
    {
        return Result(result,[&]
        {
            Require(vf && ff && vc && fc && vl && fl && vl <= SIZE_MAX && fl <= SIZE_MAX,"Invalid shader memory.");
            forge::MaterialDescription p; p.vertexShader.codeFormat = vf; p.vertexShader.code.assign(vc,vc+size_t(vl));
            p.fragmentShader.codeFormat = ff; p.fragmentShader.code.assign(fc,fc+size_t(fl));
            p.depthTest = depthTest != 0; p.depthWrite = depthWrite != 0;
            p.premultipliedAlphaBlend = premultipliedAlphaBlend != 0;
            p.instanced = instanced != 0;
            return Put(std::make_shared<forge::Material>(Get<forge::RenderContext>(context)->CreateMaterial(p)));
        });
    }
    int32_t bfForgeCreateExternalTexture(uint64_t context, uint32_t width, uint32_t height, uint64_t* result)
    { return Result(result, [&] { return Put(std::make_shared<forge::Texture>(Get<forge::RenderContext>(context)->CreateExternalTexture(width, height))); }); }
    int32_t bfForgeRetainTexture(uint64_t texture, uint64_t* result)
    { return Result(result, [&] { return Put(std::make_shared<forge::Texture>(*Get<forge::Texture>(texture))); }); }
    int32_t bfForgeExportExternalTexture(uint64_t texture, intptr_t* memory, intptr_t* toCompute, intptr_t* toGraphics, uint32_t* width, uint32_t* height)
    {
        if (memory) *memory = 0; if (toCompute) *toCompute = 0; if (toGraphics) *toGraphics = 0;
        if (width) *width = 0; if (height) *height = 0;
        return Guard([&]
        {
            Require(memory && toCompute && toGraphics && width && height, "Missing external texture export output.");
            void* m = nullptr; void* a = nullptr; void* b = nullptr;
            Get<forge::Texture>(texture)->ExportExternalHandles(m, a, b, *width, *height);
            *memory = reinterpret_cast<intptr_t>(m); *toCompute = reinterpret_cast<intptr_t>(a); *toGraphics = reinterpret_cast<intptr_t>(b);
        });
    }
    int32_t bfForgePublishExternalTexture(uint64_t texture)
    { return Guard([&] { Get<forge::Texture>(texture)->PublishExternalWrite(); }); }
    int32_t bfForgeCreateRenderTarget(uint64_t context, uint32_t width, uint32_t height, uint32_t colorFormat, uint32_t depthFormat, uint64_t* result)
    {
        return Result(result,[&]
        {
            const Format colors[] = {Format::Undefined,Format::R8G8B8A8Unorm,Format::R8G8B8A8Srgb,Format::R16G16B16A16Sfloat,Format::R32G32B32A32Sfloat,Format::R32Uint,Format::R32G32Uint,Format::R32G32B32A32Uint};
            const Format depths[] = {Format::Undefined,Format::D32Sfloat,Format::D24UnormS8Uint,Format::D32SfloatS8Uint};
            Require(colorFormat < 8 && depthFormat < 4,"Invalid render target format.");
            forge::RenderTargetDescription p{}; p.width = width; p.height = height; p.colorFormat = colors[colorFormat]; p.depthFormat = depths[depthFormat];
            return Put(std::make_shared<forge::RenderTarget>(Get<forge::RenderContext>(context)->CreateRenderTarget(p)));
        });
    }
    int32_t bfForgeRenderTargetTexture(uint64_t target, uint32_t depth, uint64_t* result)
    { return Result(result,[&] { Require(depth <= 1,"Invalid attachment aspect."); auto value = Get<forge::RenderTarget>(target); return Put(std::make_shared<forge::Texture>(depth ? value->DepthTexture() : value->ColorTexture())); }); }
    static int32_t CreateTarget(uint64_t context, uint32_t width, uint32_t height, const uint32_t* colors, uint32_t colorCount, uint32_t depthFormat, uint32_t samples, bool storage, uint64_t* result)
    {
        return Result(result,[&]
        {
            Require(colorCount <= 8 && (!colorCount || colors) && depthFormat < 4,"Invalid render target layout.");
            const Format formats[] = {Format::Undefined,Format::R8G8B8A8Unorm,Format::R8G8B8A8Srgb,Format::R16G16B16A16Sfloat,Format::R32G32B32A32Sfloat,Format::R32Uint,Format::R32G32Uint,Format::R32G32B32A32Uint};
            const Format depths[] = {Format::Undefined,Format::D32Sfloat,Format::D24UnormS8Uint,Format::D32SfloatS8Uint};
            forge::RenderTargetDescription p{}; p.width = width; p.height = height; p.colorFormat = Format::Undefined; p.depthFormat = depths[depthFormat]; p.samples = samples;
            p.storage = storage;
            for (uint32_t i = 0; i < colorCount; ++i) { Require(colors[i] > 0 && colors[i] < 8,"Invalid color format."); p.colorFormats.push_back(formats[colors[i]]); }
            return Put(std::make_shared<forge::RenderTarget>(Get<forge::RenderContext>(context)->CreateRenderTarget(p)));
        });
    }
    int32_t bfForgeCreateRenderTargetMulti(uint64_t context, uint32_t width, uint32_t height, const uint32_t* colors, uint32_t colorCount, uint32_t depthFormat, uint32_t samples, uint64_t* result)
    { return CreateTarget(context,width,height,colors,colorCount,depthFormat,samples,false,result); }
    int32_t bfForgeCreateVolumeTarget(uint64_t context, uint32_t width, uint32_t height, uint32_t depth, uint64_t* result)
    {
        return Result(result,[&] {
            Require(depth > 1, "Invalid volume depth.");
            forge::RenderTargetDescription p{};
            p.width = width; p.height = height; p.volumeDepth = depth;
            p.storage = true; p.depthFormat = Format::Undefined; p.colorFormat = Format::R16G16B16A16Sfloat;
            return Put(std::make_shared<forge::RenderTarget>(Get<forge::RenderContext>(context)->CreateRenderTarget(p)));
        });
    }
    int32_t bfForgeCreateStorageTarget(uint64_t context, uint32_t width, uint32_t height, const uint32_t* colors, uint32_t colorCount, uint32_t depthFormat, uint32_t samples, uint64_t* result)
    { return CreateTarget(context,width,height,colors,colorCount,depthFormat,samples,true,result); }
    int32_t bfForgeCreateComputeProgram(uint64_t context, const char* format, const uint8_t* code, uint64_t length, uint32_t outputFormat, uint64_t* result)
    {
        return Result(result,[&]
        {
            Require(format && code && length && length <= SIZE_MAX,"Invalid compute shader code.");
            const Format formats[] = {Format::Undefined,Format::R8G8B8A8Unorm,Format::R8G8B8A8Srgb,Format::R16G16B16A16Sfloat,Format::R32G32B32A32Sfloat,Format::R32Uint,Format::R32G32Uint,Format::R32G32B32A32Uint};
            Require(outputFormat > 0 && outputFormat < 8 && outputFormat != 2,"Invalid compute output format.");
            ShaderProperties p{}; p.codeFormat = format; p.code.assign(code,code + size_t(length));
            return Put(std::make_shared<forge::ComputeProgram>(Get<forge::RenderContext>(context)->CreateComputeProgram(p,formats[outputFormat])));
        });
    }
    int32_t bfForgeDispatch(uint64_t frame, uint64_t program, uint64_t target, uint32_t x, uint32_t y, uint32_t z, uint32_t colorIndex, uint64_t inputColor, uint64_t inputDepth)
    {
        return Guard([&]
        {
            auto color = inputColor ? Get<forge::Texture>(inputColor) : nullptr;
            auto depth = inputDepth ? Get<forge::Texture>(inputDepth) : nullptr;
            Get<forge::Frame>(frame)->Dispatch(*Get<forge::ComputeProgram>(program),*Get<forge::RenderTarget>(target),x,y,z,colorIndex,color.get(),depth.get());
        });
    }
    int32_t bfForgeRenderTargetColorTexture(uint64_t target, uint32_t index, uint64_t* result)
    { return Result(result,[&] { return Put(std::make_shared<forge::Texture>(Get<forge::RenderTarget>(target)->ColorTexture(index))); }); }
    int32_t bfForgeReadRenderTargetColorRgba8(uint64_t target, uint32_t index, uint8_t* destination, uint64_t length)
    { return Guard([&] { Require(length <= SIZE_MAX,"Readback is too large."); Get<forge::RenderTarget>(target)->ReadColorRgba8(destination,size_t(length),index); }); }
    int32_t bfForgeTextureWithSampler(uint64_t texture, uint32_t filter, uint32_t u, uint32_t v, uint64_t* result)
    {
        return Result(result,[&] { SamplerProperties options{}; options.minFilter = options.magFilter = options.mipmapFilter = static_cast<Filter>(filter);
            options.addressU = static_cast<SamplerAddressMode>(u); options.addressV = static_cast<SamplerAddressMode>(v); options.addressW = SamplerAddressMode::ClampToEdge; options.maxLod = 0;
            return Put(std::make_shared<forge::Texture>(Get<forge::Texture>(texture)->WithSampler(options))); });
    }
    int32_t bfForgeBeginPassAttachments(uint64_t frame, uint64_t target, const BFForgePassOptions* options, const BFForgeColorAttachment* colors, uint32_t count)
    {
        return Guard([&]
        {
            Require(options,"Missing pass options."); forge::RenderPassOptions p{};
            p.colorLoad = static_cast<AttachmentLoadOperation>(options->colorLoad); p.depthLoad = static_cast<AttachmentLoadOperation>(options->depthLoad); p.stencilLoad = static_cast<AttachmentLoadOperation>(options->stencilLoad);
            p.colorStore = static_cast<AttachmentStoreOperation>(options->colorStore); p.depthStore = static_cast<AttachmentStoreOperation>(options->depthStore); p.stencilStore = static_cast<AttachmentStoreOperation>(options->stencilStore);
            p.clearDepth = options->clearDepth; p.clearStencil = options->clearStencil;
            Require(count <= 8 && (count == 0 || colors),"Invalid color attachment options.");
            for (uint32_t i = 0; i < count; ++i)
            {
                forge::ColorAttachmentOptions color{}; color.load = static_cast<AttachmentLoadOperation>(colors[i].load); color.store = static_cast<AttachmentStoreOperation>(colors[i].store);
                for (uint32_t j = 0; j < 4; ++j) { color.clear[j] = colors[i].clear[j]; color.clearUint[j] = colors[i].clearUint[j]; }
                p.colors.push_back(color);
            }
            auto destination = target ? Get<forge::RenderTarget>(target) : nullptr;
            Get<forge::Frame>(frame)->BeginPass(destination.get(),p);
        });
    }
    int32_t bfForgeBeginPass(uint64_t frame, uint64_t target, const BFForgePassOptions* options)
    { return bfForgeBeginPassAttachments(frame,target,options,nullptr,0); }
    int32_t bfForgeReadRenderTargetRgba8(uint64_t target, uint8_t* destination, uint64_t length)
    { return Guard([&] { Require(length <= SIZE_MAX,"Readback is too large."); Get<forge::RenderTarget>(target)->ReadColorRgba8(destination,size_t(length)); }); }
    int32_t bfForgeEndPass(uint64_t frame) { return Guard([&] { Get<forge::Frame>(frame)->EndPass(); }); }
    int32_t bfForgeSetDepthTexture(uint64_t material, uint64_t texture) { return Guard([&] { Get<forge::Material>(material)->SetDepthTexture(*Get<forge::Texture>(texture)); }); }
    int32_t bfForgeCreateMaterialDepthStencil(uint64_t context, const char* vf, const uint8_t* vc, uint64_t vl,
        const char* ff, const uint8_t* fc, uint64_t fl, const BFForgeDepthStencil* state, int32_t blend, int32_t instanced, uint64_t* result)
    { return bfForgeCreateMaterialForTargets(context,vf,vc,vl,ff,fc,fl,state,blend,instanced,0,0,result); }
    int32_t bfForgeCreateMaterialForTargets(uint64_t context, const char* vf, const uint8_t* vc, uint64_t vl,
        const char* ff, const uint8_t* fc, uint64_t fl, const BFForgeDepthStencil* state, int32_t blend, int32_t instanced,
        uint32_t colorCount, uint32_t samples, uint64_t* result)
    {
        return Result(result,[&]
        {
            Require(vf && ff && vc && fc && vl && fl && vl <= SIZE_MAX && fl <= SIZE_MAX && state,"Invalid shader memory or depth/stencil state.");
            forge::MaterialDescription p{}; p.vertexShader.codeFormat = vf; p.vertexShader.code.assign(vc,vc+size_t(vl));
            p.fragmentShader.codeFormat = ff; p.fragmentShader.code.assign(fc,fc+size_t(fl));
            p.depthTest = state->depthTest != 0; p.depthWrite = state->depthWrite != 0; p.premultipliedAlphaBlend = blend != 0; p.instanced = instanced != 0;
            p.depthStencil.depthCompare = static_cast<CompareOperation>(state->depthCompare);
            p.depthStencil.stencilTest = state->stencilTest != 0; p.depthStencil.depthBoundsTest = state->depthBoundsTest != 0;
            p.depthStencil.minDepthBounds = state->minDepthBounds; p.depthStencil.maxDepthBounds = state->maxDepthBounds;
            p.depthStencil.usesDepthTexture = state->usesDepthTexture != 0;
            p.depthStencil.colorAttachmentCount = colorCount; p.depthStencil.samples = samples;
            const auto face = [](const BFForgeStencilFace& source)
            {
                StencilFaceState value{}; value.fail = static_cast<StencilOperation>(source.fail); value.pass = static_cast<StencilOperation>(source.pass);
                value.depthFail = static_cast<StencilOperation>(source.depthFail); value.compare = static_cast<CompareOperation>(source.compare);
                value.readMask = source.readMask; value.writeMask = source.writeMask; value.reference = source.reference; return value;
            };
            p.depthStencil.front = face(state->front); p.depthStencil.back = face(state->back);
            return Put(std::make_shared<forge::Material>(Get<forge::RenderContext>(context)->CreateMaterial(p)));
        });
    }
    int32_t bfForgeSetMaterialParameters(uint64_t owner, const uint8_t* data, uint32_t length) { return Guard([&] { Get<forge::Material>(owner)->SetParameters(data,length); }); }
    int32_t bfForgeSetComputeParameters(uint64_t owner, const uint8_t* data, uint32_t length) { return Guard([&] { Get<forge::ComputeProgram>(owner)->SetParameters(data,length); }); }
    int32_t bfForgeCreateStorageBuffer(uint64_t context, const uint32_t* words, uint64_t count, uint64_t* result)
    {
        return Result(result,[&] { Require(count <= SIZE_MAX,"Invalid storage buffer size.");
            return Put(Get<forge::RenderContext>(context)->CreateStorageBuffer(words,size_t(count))); });
    }
    int32_t bfForgeRetainStorageBuffer(uint64_t buffer, uint64_t* result)
    { return Result(result,[&] { return Put(Get<Buffer>(buffer)); }); }
    int32_t bfForgeSetMaterialStorageBuffer(uint64_t owner, uint64_t buffer)
    { return Guard([&] { Get<forge::Material>(owner)->SetStorageBuffer(buffer ? Get<Buffer>(buffer) : nullptr); }); }
    int32_t bfForgeSetComputeStorageBuffer(uint64_t owner, uint64_t buffer)
    { return Guard([&] { Get<forge::ComputeProgram>(owner)->SetStorageBuffer(buffer ? Get<Buffer>(buffer) : nullptr); }); }
    int32_t bfForgeSetMaterialTextureParameter(uint64_t owner, uint32_t index, uint64_t texture) { return Guard([&] { auto value = texture ? Get<forge::Texture>(texture) : nullptr; Get<forge::Material>(owner)->SetTextureParameter(index,value.get()); }); }
    int32_t bfForgeSetComputeTextureParameter(uint64_t owner, uint32_t index, uint64_t texture) { return Guard([&] { auto value = texture ? Get<forge::Texture>(texture) : nullptr; Get<forge::ComputeProgram>(owner)->SetTextureParameter(index,value.get()); }); }
    int32_t bfForgeCreateComputeBuffer(uint64_t context, uint32_t words, uint64_t* result)
    { return Result(result,[&] { return Put(Get<forge::RenderContext>(context)->CreateComputeBuffer(words)); }); }
    int32_t bfForgeDispatchBuffer(uint64_t frame, uint64_t program, uint64_t target, uint32_t x, uint32_t y, uint32_t z, uint32_t index, uint64_t color, uint64_t depth, uint64_t ids, uint64_t work, uint64_t offset)
    {
        return Guard([&] {
            auto c = color ? Get<forge::Texture>(color) : nullptr;
            auto d = depth ? Get<forge::Texture>(depth) : nullptr;
            auto i = ids ? Get<forge::Texture>(ids) : nullptr;
            Get<forge::Frame>(frame)->Dispatch(*Get<forge::ComputeProgram>(program), *Get<forge::RenderTarget>(target),
                x,y,z,index,c.get(),d.get(),i.get(),Get<Buffer>(work),offset);
        });
    }
    int32_t bfForgeDispatchWithIds(uint64_t frame, uint64_t program, uint64_t target, uint32_t x, uint32_t y, uint32_t z, uint32_t index, uint64_t color, uint64_t depth, uint64_t ids)
    { return Guard([&] { auto c = color ? Get<forge::Texture>(color) : nullptr; auto d = depth ? Get<forge::Texture>(depth) : nullptr; auto i = ids ? Get<forge::Texture>(ids) : nullptr;
        Get<forge::Frame>(frame)->Dispatch(*Get<forge::ComputeProgram>(program),*Get<forge::RenderTarget>(target),x,y,z,index,c.get(),d.get(),i.get()); }); }
    int32_t bfForgeSetIdTexture(uint64_t material, uint64_t texture) { return Guard([&] { Get<forge::Material>(material)->SetIdTexture(*Get<forge::Texture>(texture)); }); }
    int32_t bfForgeSetDrawIdentity(uint64_t frame, uint32_t objectId, uint32_t materialId)
    { return Guard([&] { Get<forge::Frame>(frame)->SetDrawIdentity(objectId,materialId); }); }
    int32_t bfForgeTextureColorFormat(uint64_t texture, uint32_t* format)
    {
        return Guard([&] {
            Require(format,"Missing color format output.");
            const Format formats[] = {Format::Undefined,Format::R8G8B8A8Unorm,Format::R8G8B8A8Srgb,Format::R16G16B16A16Sfloat,Format::R32G32B32A32Sfloat,Format::R32Uint,Format::R32G32Uint,Format::R32G32B32A32Uint};
            const auto actual = Get<forge::Texture>(texture)->ColorFormat();
            for (uint32_t i = 0; i < 8; ++i) if (formats[i] == actual) { *format = i; return; }
            throw std::invalid_argument("Unsupported texture color format.");
        });
    }
    int32_t bfForgeReadRenderTargetColorUint32(uint64_t target, uint32_t index, uint8_t* destination, uint64_t length)
    { return Guard([&] { Require(length <= SIZE_MAX,"Readback too large."); Get<forge::RenderTarget>(target)->ReadColorUint32(destination,size_t(length),index); }); }
    int32_t bfForgeSetTexture(uint64_t material, uint64_t texture) { return Guard([&] { Get<forge::Material>(material)->SetTexture(*Get<forge::Texture>(texture)); }); }
    int32_t bfForgeSetBaseColor(uint64_t material, const float* rgba) { return Guard([&] { Get<forge::Material>(material)->SetBaseColor(Color(rgba)); }); }
    int32_t bfForgeSetView(uint64_t frame, const float* matrix, float fov, float nearPlane, float farPlane, const float* clear)
    {
        return Guard([&] { forge::RenderView view; view.view = Matrix(matrix); view.verticalFovRadians = fov;
            view.nearPlane = nearPlane; view.farPlane = farPlane; view.clearColor = Color(clear); Get<forge::Frame>(frame)->SetView(view); });
    }
    int32_t bfForgeSetShaderTime(uint64_t frame, float seconds)
    { return Guard([&] { Get<forge::Frame>(frame)->SetShaderTime(seconds); }); }
    int32_t bfForgeDraw(uint64_t frame, uint64_t mesh, uint64_t material, const float* matrix)
    { return Guard([&] { Get<forge::Frame>(frame)->Draw(*Get<forge::Mesh>(mesh),*Get<forge::Material>(material),Matrix(matrix)); }); }
    int32_t bfForgeDrawWithUv(uint64_t frame, uint64_t mesh, uint64_t material, const float* matrix, const float* uvTransform)
    { return Guard([&] { Get<forge::Frame>(frame)->Draw(*Get<forge::Mesh>(mesh),*Get<forge::Material>(material),Matrix(matrix),Color(uvTransform)); }); }
    int32_t bfForgeDrawInstanced(uint64_t frame, uint64_t mesh, uint64_t material, uint64_t instances)
    { return Guard([&] { Get<forge::Frame>(frame)->DrawInstanced(*Get<forge::Mesh>(mesh),*Get<forge::Material>(material),*Get<forge::InstanceBuffer>(instances)); }); }
    int32_t bfForgeDrawInstancedTransformed(uint64_t frame, uint64_t mesh, uint64_t material, uint64_t instances, const float* matrix)
    { return Guard([&] { Get<forge::Frame>(frame)->DrawInstanced(*Get<forge::Mesh>(mesh),*Get<forge::Material>(material),*Get<forge::InstanceBuffer>(instances),Matrix(matrix)); }); }
    int32_t bfForgeDrawInstancedPrefix(uint64_t frame, uint64_t mesh, uint64_t material, uint64_t instances, const float* matrix, uint32_t count)
    { return Guard([&] { Require(count > 0,"Instance prefix must be positive."); Get<forge::Frame>(frame)->DrawInstanced(*Get<forge::Mesh>(mesh),*Get<forge::Material>(material),*Get<forge::InstanceBuffer>(instances),Matrix(matrix),count); }); }
    double bfForgeRecordMilliseconds(uint32_t* passCount)
    {
        const auto& timing = bifrost::detail::cpuFrame;
        if (passCount) *passCount = static_cast<uint32_t>(timing.passCount);
        return timing.record;
    }
    int32_t bfForgePresent(uint64_t frame) { return Guard([&] { Get<forge::Frame>(frame)->Present(); }); }
    int32_t bfForgeCancel(uint64_t frame) { return Guard([&] { Get<forge::Frame>(frame)->Cancel(); }); }
}
