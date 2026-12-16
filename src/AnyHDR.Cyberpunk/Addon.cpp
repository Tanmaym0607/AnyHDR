// Optional, game-local ReShade add-on for the Cyberpunk 2077 DX12 candidate.
// This is an isolated validation target, never a global ReShade installation.
#define WIN32_LEAN_AND_MEAN
#define NOMINMAX
#include <windows.h>
#include <bcrypt.h>
#include <reshade.hpp>
#include <array>
#include <atomic>
#include <shared_mutex>
#include <mutex>
#include <unordered_map>
#include <cstring>
#include <cwchar>

using namespace reshade::api;
namespace {
struct Shader { const BYTE *bytes; size_t length; };
#include "shaders.h"

struct Settings {
    volatile LONG64 sent;
    volatile LONG variant;
    LONG reserved;
    volatile LONG64 applied;
    LONG64 padding;
};
static_assert(sizeof(Settings)==32 && offsetof(Settings,applied)==16);
using Variants=std::array<pipeline,6>;
std::shared_mutex guard;
std::unordered_map<uint64_t,Variants> alternatives;
std::atomic<device*> owner{nullptr};
std::atomic<int> selected{0};
std::atomic<bool> bound{false};
std::atomic<bool> firstBind{true};
thread_local bool creating=false;
ULONGLONG nextOpen=0;
Settings *control=nullptr;

bool approvedBuild(){
    wchar_t path[MAX_PATH];
    DWORD n=GetModuleFileNameW(nullptr,path,MAX_PATH);
    if(!n||n>=MAX_PATH)return false;
    auto slash=wcsrchr(path,L'\\');
    if(!slash||_wcsicmp(slash+1,L"Cyberpunk2077.exe"))return false;
    HANDLE file=CreateFileW(path,GENERIC_READ,FILE_SHARE_READ|FILE_SHARE_DELETE,nullptr,OPEN_EXISTING,FILE_FLAG_SEQUENTIAL_SCAN,nullptr);
    if(file==INVALID_HANDLE_VALUE)return false;
    BCRYPT_HASH_HANDLE hash=nullptr;
    BYTE digest[32]{};
    BCRYPT_ALG_HANDLE algorithm=nullptr;
    bool ok=BCryptOpenAlgorithmProvider(&algorithm,BCRYPT_SHA256_ALGORITHM,nullptr,0)==0&&
        BCryptCreateHash(algorithm,&hash,nullptr,0,nullptr,0,0)==0;
    BYTE buffer[32768];
    while(ok){
        DWORD read=0;
        if(!ReadFile(file,buffer,sizeof(buffer),&read,nullptr)){ok=false;break;}
        if(!read)break;
        ok=BCryptHashData(hash,buffer,read,0)==0;
    }
    if(ok)ok=BCryptFinishHash(hash,digest,32,0)==0;
    if(hash)BCryptDestroyHash(hash);
    if(algorithm)BCryptCloseAlgorithmProvider(algorithm,0);
    CloseHandle(file);
    constexpr BYTE expected[32]={0xd9,0xe5,0x67,0x07,0x1c,0xf2,0x3b,0x4d,0x7b,0xa2,0xcc,0x6c,0x2e,0x9c,0x23,0x33,
        0xda,0x43,0x29,0x2a,0xba,0x3a,0x5a,0x54,0x05,0xc4,0x75,0x2b,0x90,0xd2,0x99,0xb2};
    if(!ok||std::memcmp(digest,expected,sizeof(expected)))return false;
    if(n+20>=MAX_PATH)return false;
    for(const auto marker:{L"EasyAntiCheat",L"BattlEye"}){
        std::wcscpy(slash+1,marker);
        if(GetFileAttributesW(path)!=INVALID_FILE_ATTRIBUTES||GetLastError()!=ERROR_FILE_NOT_FOUND)return false;
    }
    std::wcscpy(slash+1,L"renodx*.addon64");
    WIN32_FIND_DATAW data{};
    auto other=FindFirstFileW(path,&data);
    if(other!=INVALID_HANDLE_VALUE){FindClose(other);return false;}
    return GetLastError()==ERROR_FILE_NOT_FOUND;
}
uint32_t stageId(const shader_desc &shader){
    auto bytes=static_cast<const BYTE*>(shader.code);
    uint32_t value=~0u;
    for(size_t i=0;i<shader.code_size;i++){
        value^=bytes[i];
        for(int bit=0;bit<8;bit++)value=(value>>1)^((value&1)?0xedb88320u:0u);
    }
    return ~value;
}
void onDevice(device *d){
    if(d->get_api()!=device_api::d3d12||owner.load()||!approvedBuild())return;
    device *empty=nullptr;
    if(owner.compare_exchange_strong(empty,d))
        reshade::log::message(reshade::log::level::info,"Verified Cyberpunk 2077 DX12 build.");
}
void release(device *d,Variants &list){
    for(auto p:list)if(p.handle)d->destroy_pipeline(p);
}
void onPipeline(device *d,pipeline_layout layout,uint32_t count,const pipeline_subobject *parts,pipeline original){
    if(creating||owner.load()!=d||!original.handle)return;
    for(uint32_t i=0;i<count;i++){
        if(parts[i].type!=pipeline_subobject_type::compute_shader||parts[i].count!=1||!parts[i].data)continue;
        auto desc=*static_cast<const shader_desc*>(parts[i].data);
        if(!desc.code||!desc.code_size)return;
        auto id=stageId(desc);
        const Shader *versions=id==0x71f27445?lut_71F27445:id==0x97ca5a85?lut_97CA5A85:nullptr;
        if(!versions)return;
        // Create alternate PSOs without touching the original or its root signature.
        Variants result{};
        creating=true;
        for(size_t j=0;j<result.size();j++){
            desc.code=versions[j].bytes;
            desc.code_size=versions[j].length;
            pipeline_subobject cs{pipeline_subobject_type::compute_shader,1,&desc};
            if(!d->create_pipeline(layout,1,&cs,&result[j])){
                reshade::log::message(reshade::log::level::warning,"Scene LUT pipeline creation failed. Keeping game pipeline.");
                release(d,result);
                creating=false;
                return;
            }
        }
        creating=false;
        bool added=false;
        {std::unique_lock lock(guard);added=alternatives.emplace(original.handle,result).second;}
        if(!added)release(d,result);
        else reshade::log::message(reshade::log::level::info,id==0x71f27445?"Prepared scene LUT 71F27445.":"Prepared scene LUT 97CA5A85.");
        return;
    }
}
void onRemove(device *d,pipeline original){
    if(creating||owner.load()!=d)return;
    Variants result;
    {
        std::unique_lock lock(guard);
        auto it=alternatives.find(original.handle);
        if(it==alternatives.end())return;
        result=it->second;
        alternatives.erase(it);
    }
    release(d,result);
}
void onBind(command_list *cmd,pipeline_stage stages,pipeline active){
    const int variant=selected.load(std::memory_order_relaxed);
    if(!variant||!(static_cast<uint32_t>(stages)&static_cast<uint32_t>(pipeline_stage::compute_shader))||cmd->get_device()!=owner.load())return;
    pipeline replacement;
    {
        std::shared_lock lock(guard);
        auto found=alternatives.find(active.handle);
        if(found==alternatives.end())return;
        replacement=found->second[variant-1];
    }
    cmd->bind_pipeline(pipeline_stage::all_compute,replacement);
    if(firstBind.exchange(false))
        reshade::log::message(reshade::log::level::info,"Bound AnyHDR scene LUT in HDR10 PQ.");
    bound.store(true);
}
void disconnect(){
    selected.store(0);
    bound.store(false);
    if(control){UnmapViewOfFile(control);control=nullptr;}
}
void onPresent(command_queue*,swapchain *swap,const rect*,const rect*,uint32_t,const rect*){
    if(swap->get_device()!=owner.load())return;
    std::unique_lock lock(guard);
    const ULONGLONG now=GetTickCount64();
    if(swap->get_color_space()!=color_space::hdr10_pq){disconnect();return;}
    if(!control&&now>=nextOpen){
        nextOpen=now+500;
        wchar_t name[80];
        swprintf(name,80,L"Local\\AnyHDR.CP2077.v1.%lu",GetCurrentProcessId());
        auto file=OpenFileMappingW(FILE_MAP_READ|FILE_MAP_WRITE,FALSE,name);
        if(file){
            control=static_cast<Settings*>(MapViewOfFile(file,FILE_MAP_READ|FILE_MAP_WRITE,0,0,sizeof(Settings)));
            CloseHandle(file);
        }
    }
    if(!control)return;
    const auto stamp=InterlockedCompareExchange64(&control->sent,0,0);
    int variant=control->variant;
    if(stamp<=0||stamp>static_cast<LONG64>(now)+100||static_cast<LONG64>(now)-stamp>2500||variant<0||variant>6){disconnect();return;}
    if(variant!=selected.load())InterlockedExchange64(&control->applied,0);
    if(bound.exchange(false)&&variant!=0&&variant==selected.load())InterlockedExchange64(&control->applied,now);
    selected.store(variant);
}
void onDestroy(device *d){
    if(owner.load()!=d)return;
    owner.store(nullptr);
    std::unique_lock lock(guard);
    disconnect();
    for(auto &entry:alternatives)release(d,entry.second);
    alternatives.clear();
}
}
extern "C" __declspec(dllexport) const char *NAME="AnyHDR - Cyberpunk 2077";
extern "C" __declspec(dllexport) const char *DESCRIPTION="HDR10 PQ scene LUT validation. Original game pipeline without the AnyHDR session.";
BOOL WINAPI DllMain(HMODULE self,DWORD reason,LPVOID){
    using namespace reshade;
    if(reason==DLL_PROCESS_ATTACH){
        wchar_t path[MAX_PATH];
        DWORD length=GetModuleFileNameW(nullptr,path,MAX_PATH);
        const auto leaf=length&&length<MAX_PATH?wcsrchr(path,L'\\'):nullptr;
        if(!leaf||_wcsicmp(leaf+1,L"Cyberpunk2077.exe")||!register_addon(self))return FALSE;
        register_event<addon_event::init_device>(onDevice);
        register_event<addon_event::init_pipeline>(onPipeline);
        register_event<addon_event::destroy_pipeline>(onRemove);
        register_event<addon_event::bind_pipeline>(onBind);
        register_event<addon_event::present>(onPresent);
        register_event<addon_event::destroy_device>(onDestroy);
    }else if(reason==DLL_PROCESS_DETACH)unregister_addon(self);
    return TRUE;
}
