#pragma once
#include "../../Core/Shaders/ShaderProperties.h"
#include "../../Core/Resources/Format.h"
namespace bifrost::forge::detail
{
    // Completes only absent fragment output locations with typed zeros; authored outputs are unchanged.
    ShaderProperties CompleteFragmentAttachments(const ShaderProperties& source, const std::vector<Format>& formats);
}
