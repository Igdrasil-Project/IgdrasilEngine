#pragma once
#ifdef IGDRASIL_ENCRYPTED_BUNDLE
#include <memory>
#include <algorithm>
#include <vector>
#include <climits>
#include <cstdio>
#ifdef _WIN32
#include <bcrypt.h>
#pragma comment(lib, "bcrypt.lib")
#else
#include <openssl/evp.h>
#include <sys/mman.h>
#include <unistd.h>
#include <system_error>
#endif
#ifdef IGDRASIL_STEAM_APP_ID
#include "steam_bundle.h"
#endif

namespace
{
    // Match AssemblyBundleWriter: AES-256-CBC, zero padding retained for Brotli.
    void DecryptBundle(unsigned char* bytes, int size, bootloader_payload::KeyBytes<32> bundleKey)
    {
        using namespace bootloader_payload;
        static_assert(sizeof(bundleKey.bytes) == 32);
#ifdef _WIN32
        BCRYPT_KEY_HANDLE key = nullptr;
        if (BCryptGenerateSymmetricKey(BCRYPT_AES_CBC_ALG_HANDLE, &key, nullptr, 0,
            bundleKey.bytes, sizeof(bundleKey.bytes), 0) < 0)
            throw std::runtime_error("Cannot initialize AES.");
        unsigned char iv[16];
        std::copy_n(bundleIV, sizeof(iv), iv);
        ULONG written = 0;
        const auto status = BCryptDecrypt(key, bytes, size, nullptr, iv, sizeof(iv), bytes, size, &written, 0);
        BCryptDestroyKey(key);
        if (status < 0 || written != static_cast<ULONG>(size))
            throw std::runtime_error("Cannot decrypt assembly bundle.");
#else
        std::unique_ptr<EVP_CIPHER_CTX, decltype(&EVP_CIPHER_CTX_free)> context(
            EVP_CIPHER_CTX_new(), EVP_CIPHER_CTX_free);
        int written = 0, tail = 0;
        unsigned char finalBlock[EVP_MAX_BLOCK_LENGTH];
        if (!context || EVP_DecryptInit_ex(context.get(), EVP_aes_256_cbc(), nullptr, bundleKey.bytes, bundleIV) != 1
            || EVP_CIPHER_CTX_set_padding(context.get(), 0) != 1
            || EVP_DecryptUpdate(context.get(), bytes, &written, bytes, size) != 1
            || EVP_DecryptFinal_ex(context.get(), finalBlock, &tail) != 1 || written != size || tail != 0)
            throw std::runtime_error("Cannot decrypt assembly bundle.");
#endif
    }

    auto PrepareBundle(const std::filesystem::path& base, bootloader_payload::KeyBytes<32> bundleKey)
    {
#ifdef _WIN32
        const std::filesystem::path path(reinterpret_cast<const char8_t*>(bootloader_payload::bundlePath));
#else
        const std::filesystem::path path(reinterpret_cast<const char*>(bootloader_payload::bundlePath));
#endif
        std::ifstream input(base / path, std::ios::binary | std::ios::ate);
        const auto length = static_cast<std::streamoff>(input.tellg());
        if (length <= 0 || length > INT_MAX || length % 16)
            throw std::runtime_error("Missing or invalid encrypted assembly bundle.");
        const int size = static_cast<int>(length);
#ifdef _WIN32
        GUID id{};
        if (BCryptGenRandom(nullptr, reinterpret_cast<PUCHAR>(&id), sizeof(id), BCRYPT_USE_SYSTEM_PREFERRED_RNG) < 0)
            throw std::runtime_error("Cannot generate bundle mapping name.");
        wchar_t name[64];
        swprintf_s(name, L"Local\\Igdrasil-%08lx%04x%04x-%lu", id.Data1, id.Data2, id.Data3, GetCurrentProcessId());
        std::unique_ptr<void, decltype(&CloseHandle)> mapping(
            CreateFileMappingW(INVALID_HANDLE_VALUE, nullptr, PAGE_READWRITE, 0, size, name), CloseHandle);
        if (!mapping || GetLastError() == ERROR_ALREADY_EXISTS)
            throw std::runtime_error("Cannot create bundle mapping.");
        std::unique_ptr<void, decltype(&UnmapViewOfFile)> view(
            MapViewOfFile(mapping.get(), FILE_MAP_WRITE, 0, 0, size), UnmapViewOfFile);
        if (!view) throw std::runtime_error("Cannot map assembly bundle.");
        auto* bytes = static_cast<unsigned char*>(view.get());
#else
        std::vector<unsigned char> buffer(size);
        auto* bytes = buffer.data();
#endif
        if (!input.seekg(0).read(reinterpret_cast<char*>(bytes), size))
            throw std::runtime_error("Cannot read assembly bundle.");
        DecryptBundle(bytes, size, bundleKey);
#ifdef _WIN32
        if (!SetEnvironmentVariableW(L"IGDRASIL_BUNDLE_STREAM", name))
            throw std::runtime_error("Cannot pass bundle mapping to bootstrap.");
        return mapping;
#else
        // The bootstrap reads this compressed data stream after exec, so omit MFD_CLOEXEC.
        const int fd = memfd_create("igdrasil-bundle", 0);
        if (fd < 0)
            throw std::system_error(errno, std::generic_category(), "Cannot create bundle memory file");
        std::unique_ptr<FILE, decltype(&fclose)> stream(fdopen(fd, "w+b"), fclose);
        if (!stream)
        {
            const int error = errno;
            close(fd);
            throw std::system_error(error, std::generic_category(), "Cannot open bundle stream");
        }
        if (std::fwrite(bytes, 1, size, stream.get()) != static_cast<size_t>(size)
            || std::fseek(stream.get(), 0, SEEK_SET) != 0)
            throw std::runtime_error("Cannot prepare bundle stream.");
        if (fd < 3 || setenv("IGDRASIL_BUNDLE_STREAM", std::to_string(fd).c_str(), 1))
            throw std::runtime_error("Cannot pass bundle stream to bootstrap.");
        return stream;
#endif
    }
}
#endif
