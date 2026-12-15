#ifndef JELLBELL_PHYSICS_H
#define JELLBELL_PHYSICS_H

#include <stdint.h>

#if defined(_WIN32)
  #if defined(JELLBELL_PHYSICS_EXPORT)
    #define JB_API __declspec(dllexport)
  #else
    #define JB_API __declspec(dllimport)
  #endif
  #define JB_CALL __cdecl
#else
  #define JB_API __attribute__((visibility("default")))
  #define JB_CALL
#endif
#if defined(__cplusplus)
  #define JB_NOEXCEPT noexcept
extern "C" {
#else
  #define JB_NOEXCEPT
#endif

enum { JB_ABI = 1, JB_MAX_BODIES = 1024, JB_OK = 0, JB_INVALID = 1 };

typedef struct jb_body { double x, y, z, scale; } jb_body;
typedef struct jb_environment { double center_x, center_z, limit, speed; } jb_environment;

JB_API int32_t JB_CALL jb_physics_abi_version(void) JB_NOEXCEPT;
// Solids use strict open-interval contact; X then Z preserves wall sliding.
// Inputs and outputs are separate writable/readable ranges owned by caller.
// Any invalid input returns JB_INVALID without writing output.
JB_API int32_t JB_CALL jb_physics_move(const jb_body* player, const jb_environment* environment,
    double dt, double horizontal, double vertical, const jb_body* solids, uint32_t solid_count,
    jb_body* output) JB_NOEXCEPT;
// Contact bytes are 0 or 1 in input goal order. Goal Y boundaries are inclusive.
// output_capacity is in bytes; null arrays allowed only with zero entries.
JB_API int32_t JB_CALL jb_physics_goals(const jb_body* player, const jb_body* goals, uint32_t goal_count,
    uint8_t* contacts, uint32_t output_capacity) JB_NOEXCEPT;

#if defined(__cplusplus)
}
#endif
#endif
