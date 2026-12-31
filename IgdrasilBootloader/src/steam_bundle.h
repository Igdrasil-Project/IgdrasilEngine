#pragma once

#include <steam/steam_api.h>
#include <vector>
#ifndef _WIN32
#include <openssl/hmac.h>
#endif

namespace bootloader_payload
{
    struct SteamLicense
    {
        AppId_t appId;
        DepotId_t depotId;
        bool subscribed;
    };

    // Require a Steam launch. RestartAppIfNecessary would make BIsSubscribed always true.
    inline SteamLicense CheckSteamLicense()
    {
        if (!SteamAPI_Init()) throw std::runtime_error("Steam initialization failed. Launch the game from Steam.");
        struct Shutdown
        {
            ~Shutdown() { SteamAPI_Shutdown(); }
        } shutdown;

        auto* utils = SteamUtils();
        auto* apps = SteamApps();
        if (!utils || !apps) throw std::runtime_error("Steam interfaces unavailable.");
        const auto id = utils->GetAppID();
        const bool subscribed = apps->BIsSubscribed();
        if (id != IGDRASIL_STEAM_APP_ID || !subscribed)
            throw std::runtime_error("Steam license or application mismatch.");

        // Mount order varies with platform, language and installed DLC.
        for (uint32 capacity = 32; capacity <= 65536; capacity *= 2)
        {
            std::vector<DepotId_t> depots(capacity);
            const auto count = apps->GetInstalledDepots(id, depots.data(), capacity);
            for (uint32 i = 0; i < count && i < capacity; ++i)
                if (depots[i] == IGDRASIL_STEAM_DEPOT_ID)
                    return { id, depots[i], subscribed };
            if (count < capacity) break;
        }
        throw std::runtime_error("Steam could not confirm the required depot. Verify the installed game files.");
    }

    inline KeyBytes<32> SteamBundleKey(const SteamLicense& license)
    {
        // Match AssemblyBundleWriter.CreateBundleKey on both x64 targets.
        unsigned char context[9]{};
        for (unsigned i = 0; i < 4; ++i)
        {
            context[i] = static_cast<unsigned char>(license.appId >> (8 * i));
            context[4 + i] = static_cast<unsigned char>(license.depotId >> (8 * i));
        }
        context[8] = static_cast<unsigned char>(license.subscribed);
        auto root = BuildBundleKey();
        KeyBytes<32> result{};
#ifdef _WIN32
        if (BCryptHash(BCRYPT_HMAC_SHA256_ALG_HANDLE, root.bytes, sizeof(root.bytes),
            context, sizeof(context), result.bytes, sizeof(result.bytes)) < 0)
#else
        if (!HMAC(EVP_sha256(), root.bytes, sizeof(root.bytes), context, sizeof(context), result.bytes, nullptr))
#endif
            throw std::runtime_error("Cannot derive Steam bundle key.");
        return result;
    }
}
