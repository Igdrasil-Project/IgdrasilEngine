#include "FragmentAttachmentOutputs.h"
#include "ColorFormats.h"
#include <cstring>
#include <algorithm>
#include <map>
#include <set>
#include <functional>
#include <stdexcept>

namespace bifrost::forge::detail
{
    ShaderProperties CompleteFragmentAttachments(const ShaderProperties& source, const std::vector<Format>& formats)
    {
        if (source.codeFormat != "spirv" || source.code.size() < 20 || source.code.size()%4)
            throw std::invalid_argument("Attachment completion requires SPIR-V.");
        std::vector<uint32_t> words(source.code.size()/4); std::memcpy(words.data(),source.code.data(),source.code.size());
        if (words[0] != 0x07230203) throw std::invalid_argument("Invalid SPIR-V header.");
        std::map<uint32_t,std::vector<uint32_t>> types;
        std::map<uint32_t,uint32_t> locations, constants, outputs;
        std::map<std::pair<uint32_t,uint32_t>,uint32_t> members;
        std::set<uint32_t> entryFunctions, interface;
        std::set<std::pair<uint32_t,uint32_t>> builtinMembers;
        size_t firstType = words.size(), firstFunction = words.size();
        for (size_t i = 5; i < words.size();)
        {
            const auto count = words[i] >> 16, op = words[i] & 65535;
            if (!count || count > words.size()-i) throw std::invalid_argument("Invalid SPIR-V instruction.");
            if ((op >= 19 && op <= 39 && count < 2) || ((op == 21 || op == 23 || op == 24 || op == 28 || op == 32) && count < 4) || (op == 22 && count < 3) || (op == 54 && count < 5))
                throw std::invalid_argument("Truncated SPIR-V type or function.");
            if (op >= 19 && op <= 39) { firstType = (std::min)(firstType,i); types[words[i+1]] = {words.begin()+i,words.begin()+i+count}; }
            if (op == 43 && count == 4) constants[words[i+2]] = words[i+3];
            if (op == 71 && count >= 4 && words[i+2] == 30) locations[words[i+1]] = words[i+3];
            if (op == 72 && count >= 5 && words[i+3] == 30) members[{words[i+1],words[i+2]}] = words[i+4];
            if (op == 72 && count >= 5 && words[i+3] == 11) builtinMembers.insert({words[i+1],words[i+2]});
            if (op == 59 && count >= 4 && words[i+3] == 3) outputs[words[i+2]] = words[i+1];
            if (op == 54) firstFunction = (std::min)(firstFunction,i);
            if (op == 15 && count >= 4 && words[i+1] == 4)
            {
                const auto* name = reinterpret_cast<const char*>(words.data()+i+3);
                const auto* nameLimit = name+(count-3)*4;
                const auto* end = std::find(name,nameLimit,'\0');
                if (end == nameLimit) throw std::invalid_argument("Unterminated SPIR-V entry point name.");
                if (std::string(name,end) == "main")
                {
                    entryFunctions.insert(words[i+2]);
                    const auto nameEnd = i+3+(size_t(end-name)+4)/4;
                    interface.insert(words.begin()+nameEnd,words.begin()+i+count);
                }
            }
            i += count;
        }
        if (entryFunctions.empty() || firstFunction == words.size()) throw std::invalid_argument("Missing fragment entry point.");
        std::set<uint32_t> occupied; std::map<uint32_t,bool> unsignedOutputs;
        std::function<uint32_t(uint32_t,uint32_t,unsigned)> cover = [&](uint32_t type, uint32_t location, unsigned level) -> uint32_t
        {
            if (level > 32 || !types.count(type)) throw std::invalid_argument("Unsupported fragment output type.");
            const auto& t = types.at(type); const auto op = t[0]&65535;
            if (op == 32) return cover(t[3],location,level+1);
            uint32_t next = location;
            if (op == 30)
            {
                for (uint32_t member = 0; member+2 < t.size(); ++member)
                { if (builtinMembers.count({type,member})) continue; auto found = members.find({type,member}); next = cover(t[member+2],found == members.end() ? next : found->second,level+1); }
                return next;
            }
            if (op == 28 || op == 24)
            {
                if (op == 28 && !constants.count(t[3])) throw std::invalid_argument("Fragment output arrays require a literal constant size.");
                auto length = op == 28 ? constants.at(t[3]) : t[3];
                if (length > 32) throw std::invalid_argument("Fragment output array is too large.");
                for (uint32_t j = 0; j < length; ++j) next = cover(t[2],next,level+1);
                return next;
            }
            occupied.insert(location);
            const auto& scalar = op == 23 ? types.at(t[2]) : t;
            const auto scalarOp = scalar[0]&65535;
            if (scalarOp != 21 && scalarOp != 22) throw std::invalid_argument("Unsupported fragment color scalar type.");
            unsignedOutputs[location] = scalarOp == 21 && scalar.at(3) == 0;
            if (scalarOp == 21 && scalar.at(3) != 0) throw std::invalid_argument("Signed fragment outputs require a signed color format, which Forge does not expose.");
            return location+1;
        };
        for (const auto& output : outputs) if (interface.count(output.first))
        {
            if (locations.count(output.first)) cover(output.second,locations.at(output.first),0);
            else
            {
                const auto& pointer = types.at(output.second); const auto type = pointer.at(3);
                if (std::any_of(members.begin(),members.end(),[&](const auto& member) { return member.first.first == type; })) cover(type,0,0);
            }
        }
        for (const auto& output : unsignedOutputs)
            if (output.first < formats.size() && formats[output.first] != Format::Undefined && output.second != IsUnsignedColor(formats[output.first]))
                throw std::invalid_argument("Fragment output numeric type does not match color attachment " + std::to_string(output.first));
        std::vector<uint32_t> annotations, globals, variables, stores;
        auto id = words[3];
        if (id > UINT32_MAX-128) throw std::invalid_argument("SPIR-V ID bound is too large for attachment completion.");
        const auto emit = [](std::vector<uint32_t>& into,uint32_t op,std::initializer_list<uint32_t> operands)
        { into.push_back(uint32_t(operands.size()+1)<<16|op); into.insert(into.end(),operands); };
        const auto typeFor = [&](uint32_t op,std::vector<uint32_t> operands)
        {
            for (const auto& t : types) if ((t.second[0]&65535) == op && std::vector<uint32_t>(t.second.begin()+2,t.second.end()) == operands) return t.first;
            const auto result = id++; std::vector<uint32_t> instruction{uint32_t(operands.size()+2)<<16|op,result}; instruction.insert(instruction.end(),operands.begin(),operands.end());
            types[result] = instruction; globals.insert(globals.end(),instruction.begin(),instruction.end()); return result;
        };
        for (uint32_t location = 0; location < formats.size(); ++location)
        {
            if (formats[location] == Format::Undefined || occupied.count(location)) continue;
            const bool integer = IsUnsignedColor(formats[location]);
            auto type = integer ? typeFor(21,{32,0}) : typeFor(22,{32});
            const auto channels = integer ? UnsignedChannels(formats[location]) : 4;
            if (channels > 1) type = typeFor(23,{type,uint32_t(channels)});
            const auto pointer = typeFor(32,{3,type}), zero = id++, variable = id++;
            emit(globals,46,{type,zero}); emit(globals,59,{pointer,variable,3});
            emit(annotations,71,{variable,30,location}); emit(stores,62,{variable,zero}); variables.push_back(variable);
        }
        if (variables.empty()) return source;
        std::vector<uint32_t> result(words.begin(),words.begin()+5); result[3] = id;
        uint32_t function = 0;
        for (size_t i = 5; i < words.size();)
        {
            auto count = words[i] >> 16; const auto op = words[i]&65535;
            if (i == firstType) result.insert(result.end(),annotations.begin(),annotations.end());
            if (i == firstFunction) result.insert(result.end(),globals.begin(),globals.end());
            if (op == 54) function = words[i+2];
            if (op == 253 && entryFunctions.count(function)) result.insert(result.end(),stores.begin(),stores.end());
            const auto start = result.size(); result.insert(result.end(),words.begin()+i,words.begin()+i+count);
            if (op == 15 && words[i+1] == 4 && entryFunctions.count(words[i+2]))
            { result[start] += uint32_t(variables.size())<<16; result.insert(result.end(),variables.begin(),variables.end()); }
            if (op == 56) function = 0;
            i += count;
        }
        auto patched = source; patched.code.resize(result.size()*4); std::memcpy(patched.code.data(),result.data(),patched.code.size()); return patched;
    }
}
