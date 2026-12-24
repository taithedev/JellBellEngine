#include "jellbell_physics.h"
#include <algorithm>
#include <cmath>
#include <cstddef>
#include <limits>
#include <type_traits>

static_assert(sizeof(double) == 8 && std::numeric_limits<double>::is_iec559);
static_assert(std::is_standard_layout_v<jb_body> && sizeof(jb_body)==32 && offsetof(jb_body, scale)==24);
static_assert(std::is_standard_layout_v<jb_environment> && sizeof(jb_environment)==32 && offsetof(jb_environment, speed)==24);

namespace {
constexpr double max_scene_origin = 100000.0;
constexpr double max_scale = 512.0;
constexpr double max_play_coordinate = max_scene_origin + max_scale / 2;
bool bounded(double value, double bound) noexcept { return std::isfinite(value) && std::abs(value) <= bound; }
bool valid(const jb_body& b) noexcept {
    return bounded(b.x,max_play_coordinate) && bounded(b.y,max_play_coordinate) && bounded(b.z,max_play_coordinate)
        && std::isfinite(b.scale) && b.scale > 0 && b.scale <= max_scale;
}
bool valid_list(const jb_body* entries, uint32_t count) noexcept {
    if (count > JB_MAX_BODIES || (!entries && count)) return false;
    for (uint32_t i = 0; i < count; ++i)
        if (!valid(entries[i])) return false;
    return true;
}
bool valid(const jb_environment& e) noexcept {
    return bounded(e.center_x,max_scene_origin) && bounded(e.center_z,max_scene_origin)
        && std::isfinite(e.limit) && e.limit > 0 && e.limit <= max_scale / 2
        && std::isfinite(e.speed) && e.speed >= 0.5 && e.speed <= 12;
}
bool overlaps_xz(const jb_body& b, double x, double z, double extent) noexcept {
    return std::abs(x-b.x) < extent && std::abs(z-b.z) < extent;
}
bool blocked(const jb_body& player, double x, double z, const jb_body* solids, uint32_t count) noexcept {
    for (uint32_t i = 0; i < count; ++i) {
        const auto& b = solids[i];
        const double extent=(player.scale+b.scale)*0.5;
        if (std::abs(player.y-b.y) < extent && overlaps_xz(b,x,z,extent)) return true;
    }
    return false;
}
// Detect crossing a whole solid between the start and end of one axis move.
// Endpoint checks already handle partial entry; strict perpendicular overlap
// preserves wall sliding and permits grazing a face without penetration.
bool crosses(const jb_body& player, double x, double z, const jb_body* solids, uint32_t count, bool x_axis) noexcept {
    const double start=x_axis?player.x:player.z, end=x_axis?x:z;
    for (uint32_t i=0;i<count;++i) {
        const auto& b=solids[i];
        const double extent=(player.scale+b.scale)*0.5;
        if (std::abs(player.y-b.y)>=extent ||
            std::abs((x_axis?player.z:player.x)-(x_axis?b.z:b.x))>=extent) continue;
        const double center=x_axis?b.x:b.z;
        if ((start<=center-extent && end>=center+extent) ||
            (start>=center+extent && end<=center-extent)) return true;
    }
    return false;
}
}
int32_t JB_CALL jb_physics_abi_version(void) noexcept { return JB_ABI; }
int32_t JB_CALL jb_physics_move(const jb_body* player, const jb_environment* environment,
    double dt, double horizontal, double vertical, const jb_body* solids, uint32_t count, jb_body* output) noexcept {
    if (!player || !environment || !output || !valid(*player) || !valid(*environment) ||
        !std::isfinite(dt) || dt <= 0 || dt > 0.1 || !std::isfinite(horizontal) || !std::isfinite(vertical)
        || !valid_list(solids,count)) return JB_INVALID;
    const auto& e = *environment;
    // Scale before squaring so finite input, even DBL_MAX, cannot overflow.
    const double scale = std::max({1.0,std::abs(horizontal),std::abs(vertical)});
    const double h = horizontal / scale;
    const double v = vertical / scale;
    const double magnitude = std::max(1.0 / scale,std::sqrt(h*h+v*v));
    const double span = std::max(0.0,e.limit-player->scale * 0.5);
    const double x = std::clamp(player->x+dt*e.speed*(h/magnitude),e.center_x-span,e.center_x+span);
    const double z = std::clamp(player->z+dt*e.speed*(v/magnitude),e.center_z-span,e.center_z+span);
    jb_body next = *player;
    if (!blocked(next,x,next.z,solids,count) && !crosses(next,x,next.z,solids,count,true)) next.x=x;
    if (!blocked(next,next.x,z,solids,count) && !crosses(next,next.x,z,solids,count,false)) next.z=z;
    *output=next;
    return JB_OK;
}
int32_t JB_CALL jb_physics_goals(const jb_body* player, const jb_body* goals, uint32_t count,
    uint8_t* contacts, uint32_t capacity) noexcept {
    if (!player || !valid(*player) || capacity < count || capacity > JB_MAX_BODIES
        || (!contacts && count) || !valid_list(goals,count)) return JB_INVALID;
    for (uint32_t i = 0; i < count; ++i) {
        const auto& b=goals[i];
        const double extent=(player->scale+b.scale)*0.5;
        contacts[i]=static_cast<uint8_t>(std::abs(player->y-b.y)<=extent && overlaps_xz(b,player->x,player->z,extent));
    }
    return JB_OK;
}
