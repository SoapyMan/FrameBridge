#pragma once

#include "clipboard.hpp"
#include "key_sink.hpp"

#include <string>

namespace fkremote {

enum class ClipboardMode { Off, ToFrame, ToPc, Both };

// One connected PC, over a pair of stream descriptors (ssh's stdin/stdout,
// or later an accepted socket). Runs until the peer closes, then returns.
// Held keys are released when the peer goes quiet, closes, or asks.
class Session {
  public:
    Session(int in, int out, KeySink& keys, Clipboard* clipboard);
    // 0 after an orderly close, non-zero after a protocol or I/O error.
    int run();

  private:
    bool handshake();
    bool dispatch(unsigned type, const unsigned char* payload, std::uint32_t length);
    void apply_settings(const std::string& lines);
    bool send(unsigned type, const void* payload, std::uint32_t length);
    bool status(int level, const std::string& text);
    bool write_all(const void* data, std::size_t size);
    int in_, out_;
    KeySink& keys_;
    Clipboard* clipboard_;
    ClipboardMode mode_{ClipboardMode::Off};
    std::uint64_t clipboard_seq_{};
};

} // namespace fkremote
