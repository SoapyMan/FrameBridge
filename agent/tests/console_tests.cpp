#include "console.hpp"

#include <iostream>

namespace {

struct Console : framebridge::ConsoleGuard {
    int own{};
    int away() const override { return own; }
};

int failed = 0;
void check(bool holds, const char* what) {
    std::cout << (holds ? "ok      " : "FAILED  ") << what << '\n';
    failed += !holds;
}

} // namespace

int main() {
    constexpr std::uint16_t ctrl = 29, right_ctrl = 97, alt = 56, a = 30, f1 = 59, f4 = 62, f12 = 88;
    Console console;
    check(!console.drops(f4, true), "f4 passes");
    check(!console.drops(alt, true) && !console.drops(f4, true), "alt+f4 passes");
    check(!console.drops(ctrl, true) && !console.drops(a, true), "ctrl+alt+a passes");
    check(console.drops(f1, true) && console.drops(f12, true), "ctrl+alt+f1 and f12 don't");
    check(!console.drops(f12, false), "a release always passes");
    console.drops(ctrl, false);
    check(!console.drops(f4, true), "alt+f4 after ctrl came up passes");
    console.drops(right_ctrl, true);
    check(console.drops(f4, true), "the right ctrl counts too");
    console.own = 1;
    check(!console.drops(f1, true), "from another console ctrl+alt+f1 passes");
    console.own = 0;
    console.release_all();
    check(!console.drops(f1, true), "after all keys are released f1 passes");
    return failed;
}
