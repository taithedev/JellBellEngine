#include "jellbell_physics.h"
#include <array>
#include <cmath>
#include <iostream>
#include <limits>
#include <stdexcept>

namespace {
void check(bool passed, const char* reason) {
    if (!passed) throw std::runtime_error(reason);
}
bool near(double a, double b) { return std::abs(a-b)<1e-12; }
}

int main() try {
    check(jb_physics_abi_version()==JB_ABI,"ABI version");
    constexpr jb_environment arena{0,0,4,4};
    constexpr jb_body player{0,.5,0,1};
    constexpr jb_body wall{1.3,.5,0,1};
    constexpr jb_body goal{2,.5,2,.35};
    jb_body next{};
    jb_body playing=player;
    const auto tick=[&](double h,double v) {
        check(jb_physics_move(&playing,&arena,1.0/60,h,v,&wall,1,&next)==JB_OK,"fixture movement result");
        playing=next;
    };
    for (auto i=0;i<80;++i) tick(1,0);
    check(playing.x<=.3 && playing.x>.2,"solids block fixture player");
    for (auto i=0;i<35;++i) tick(0,1);
    uint8_t contact=0;
    for (auto i=0;i<40 && !contact;++i) {
        tick(1,0);
        check(jb_physics_goals(&playing,&goal,1,&contact,1)==JB_OK,"fixture goal result");
    }
    check(contact==1,"fixture collectible won");
    check(player.x==0 && player.z==0,"source input untouched");

    constexpr jb_environment clipped{100000,100000,4,4};
    constexpr jb_body near_edge{100003.4,.5,100003.4,1};
    check(jb_physics_move(&near_edge,&clipped,.1,1,1,nullptr,0,&next)==JB_OK
        && near(next.x,100003.5) && near(next.z,100003.5),"character scaled arena clamp");
    check(jb_physics_move(&player,&arena,.1,.25,0,nullptr,0,&next)==JB_OK && near(next.x,.1),"small analog input preserved");
    constexpr double huge=std::numeric_limits<double>::max();
    check(jb_physics_move(&player,&arena,.1,huge,-huge,nullptr,0,&next)==JB_OK &&
        near(next.x,.4/std::sqrt(2.)) && near(next.z,-.4/std::sqrt(2.)),"overflow-free diagonal normalization");
    constexpr jb_body airborne_wall{.4,1.5,0,1};
    check(jb_physics_move(&player,&arena,.1,1,0,&airborne_wall,1,&next)==JB_OK &&
        near(next.x,.4),"solid Y boundary excluded");
    constexpr std::array<jb_body,3> goals{{ {0,1.5,0,1},{1,.5,0,1},{.5,1.51,0,1} }};
    std::array<uint8_t,3> contacts{{9,9,9}};
    check(jb_physics_goals(&player,goals.data(),3,contacts.data(),3)==JB_OK &&
        contacts==std::array<uint8_t,3>{{1,0,0}},"goal Y boundary inclusive, XZ strict");
    check(jb_physics_goals(&player,nullptr,0,nullptr,0)==JB_OK,"empty goals valid");
    check(jb_physics_goals(&player,goals.data(),3,contacts.data(),2)==JB_INVALID &&
        contacts==std::array<uint8_t,3>{{1,0,0}},"short output rejected before writing");
    constexpr jb_environment fast_arena{0,0,4,12};
    constexpr jb_body tiny{0,.5,0,.05};
    constexpr jb_body thin{.6,.5,0,.05};
    check(jb_physics_move(&tiny,&fast_arena,.1,1,0,&thin,1,&next)==JB_OK &&
        next.x<=thin.x-(tiny.scale+thin.scale)*.5,"thin solid blocks fast movement");
    constexpr jb_body from_right{1.2,.5,0,.05};
    check(jb_physics_move(&from_right,&fast_arena,.1,-1,0,&thin,1,&next)==JB_OK &&
        next.x>=thin.x+(tiny.scale+thin.scale)*.5,"thin solid blocks reverse movement");
    constexpr jb_body thin_z{0,.5,.6,.05};
    check(jb_physics_move(&tiny,&fast_arena,.1,0,1,&thin_z,1,&next)==JB_OK &&
        next.z<=thin_z.z-(tiny.scale+thin_z.scale)*.5,"thin solid blocks fast Z movement");
    constexpr jb_body clear_y{.6,2,0,.05};
    check(jb_physics_move(&tiny,&fast_arena,.1,1,0,&clear_y,1,&next)==JB_OK &&
        near(next.x,1.2),"nonoverlapping height allows fast movement");
    constexpr double nan=std::numeric_limits<double>::quiet_NaN();
    constexpr jb_body poisoned{0,.5,nan,1};
    next=player;
    check(jb_physics_move(&player,&arena,nan,1,0,nullptr,0,&next)==JB_INVALID && next.x==0,"invalid dt rejected before writing");
    check(jb_physics_move(&player,&arena,.1,1,0,&poisoned,1,&next)==JB_INVALID && next.x==0,"invalid solid rejected before writing");
    check(jb_physics_move(&player,&arena,.1,1,0,&wall,1025,&next)==JB_INVALID && next.x==0,"oversize input rejected before reading");
    check(jb_physics_goals(&player,&poisoned,1,contacts.data(),3)==JB_INVALID && contacts[0]==1,"invalid goal rejected before writing");
    std::cout<<"C++ ABI, movement, arena bounds, solids, goal contacts, and invalid inputs passed.\n";
    return 0;
} catch (const std::exception& error) {
    std::cerr << error.what() << '\n';
    return 1;
}
