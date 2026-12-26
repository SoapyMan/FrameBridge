// Two PCs and one Frame: which agent's capture counts (capture_claim.hpp).
#include "capture_claim.hpp"

#include <cstdio>
#include <iostream>
#include <sys/wait.h>
#include <unistd.h>

using framebridge::CaptureClaim;

int main() {
    const std::string path = "claim-test-" + std::to_string(::getpid());
    int failed = 0;
    auto check = [&failed](bool good, const char* what) {
        if (!good) {
            ++failed;
            std::cerr << "FAILED: " << what << '\n';
        }
    };
    const pid_t other = ::getppid(); // runs as long as this test does
    {
        CaptureClaim desk(path), laptop(path, other);
        check(desk.take(false), "the first may");
        check(!desk.lost(), "and keeps it");
        check(!laptop.take(true), "an automatic capture doesn't take it");
        check(!laptop.lost(), "who has nothing loses nothing");
        check(!desk.lost(), "a refused one changes nothing");
        check(laptop.take(false), "the hotkey does");
        check(desk.lost() && !laptop.lost(), "the last one counts");
        desk.drop();
        check(!laptop.lost() && !desk.take(true), "who lost it doesn't end the other's");
        check(desk.take(false) && laptop.lost(), "and it goes back");
        laptop.drop();
        desk.drop();
        check(laptop.take(true), "free once let go");
        laptop.drop();
    }
    {
        const pid_t gone = ::fork();
        if (gone == 0) {
            ::_exit(0);
        }
        ::waitpid(gone, nullptr, 0);
        {
            FILE* file = std::fopen(path.c_str(), "w");
            std::fputs(std::to_string(gone).c_str(), file);
            std::fclose(file);
        }
        CaptureClaim desk(path);
        check(desk.take(true), "an agent that died holds nothing");
    }
    for (const bool desk_first : {true, false}) {
        CaptureClaim desk(path, ::getpid(), "a"), laptop(path, other, "b");
        laptop.take(false);
        laptop.drop();
        // The headset goes on, both PCs capture by themselves.
        if (desk_first) {
            check(desk.take(true), "whoever comes first has it");
            check(laptop.take(true) && desk.lost(), "until the PC used last comes");
            check(!desk.take(true), "and not back");
        } else {
            check(laptop.take(true) && !desk.take(true) && !laptop.lost(), "the PC used last keeps it");
        }
        laptop.drop();
        desk.drop();
        desk.take(false);
        check(!laptop.take(true) && !desk.lost(), "never from one captured by hand");
        desk.drop();
        check(laptop.take(true) && desk.take(true) && laptop.lost(), "now the other was the last");
        desk.drop();
        laptop.drop();
        // The one used last may not capture at all.
        check(laptop.take(true) && !laptop.lost(), "the other gets it when it stays away");
        ::usleep(2100 * 1000);
        check(!desk.take(true) && !laptop.lost(), "and keeps it from then on");
    }
    {
        const pid_t gone = ::fork();
        if (gone == 0) {
            CaptureClaim before(path, ::getpid(), "a");
            before.take(false);
            before.drop();
            ::_exit(0);
        }
        ::waitpid(gone, nullptr, 0);
        CaptureClaim desk(path, ::getpid(), "a"), laptop(path, other, "b");
        check(laptop.take(true) && desk.take(true) && laptop.lost(), "the PC used last connected anew");
    }
    CaptureClaim nowhere("/nonexistent/claim");
    check(nowhere.take(true) && !nowhere.lost(), "without the file as before");
    ::unlink(path.c_str());
    std::cout << (failed ? "claim: failed\n" : "claim: ok\n");
    return failed != 0;
}
