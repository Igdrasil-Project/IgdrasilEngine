#pragma once
#include "../../Core/Shaders/ShaderProperties.h"
#include <cstring>
namespace bifrost::forge::detail
{
    // Detect the reserved descriptor set after shader validation, including precompiled artifacts.
    inline bool HasDecoration(const ShaderProperties& shader, uint32_t decoration, uint32_t value)
    {
        if (shader.codeFormat != "spirv" || shader.code.size() < 20 || shader.code.size()%4) return false;
        const auto word = [&](size_t index) { uint32_t value; std::memcpy(&value,shader.code.data()+index*4,4); return value; };
        for (size_t index = 5; index < shader.code.size()/4;)
        {
            const auto instruction = word(index), count = instruction>>16;
            if (!count || count > shader.code.size()/4-index) return false;
            if ((instruction & 65535) == 71 && count >= 4 && word(index+2) == decoration && word(index+3) == value) return true;
            index += count;
        }
        return false;
    }
    inline bool UsesSceneResources(const ShaderProperties& shader) { return HasDecoration(shader,34,1); }
}
