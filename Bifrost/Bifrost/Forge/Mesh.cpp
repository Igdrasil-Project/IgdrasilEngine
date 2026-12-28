#include "Mesh.h"
#include "Detail/MeshState.h"
#include "../Core/Buffers/Buffer.h"
#include "../Utils/BifrostLogging.h"
namespace bifrost::forge::detail
{
    MeshState::~MeshState()
    {
        try
        {
            if (indices && indices != vertices) owner->DestroyRetired(*indices);
            if (vertices)
            {
                if (recyclable) owner->RecycleMeshBuffer(*vertices);
                else owner->DestroyRetired(*vertices);
            }
        }
        catch (const std::exception& e) { BF_LOG_ERROR(e.what()); }
    }
}
