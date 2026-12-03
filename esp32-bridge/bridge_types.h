// Shared types. Kept in a header because the Arduino sketch preprocessor
// inserts generated function prototypes before the first statement, so any
// type used in a signature must be defined by the include block.
#pragma once

#include <stdint.h>
#include <Arduino.h>

enum FeedPhase : uint8_t { FP_IDLE, FP_FEED, FP_SUCCESS, FP_FAILED };

struct Tracked {
  bool    used;
  uint8_t mac[6];
  char    ip[16];
  bool    fed;       // installed successfully, never feed again
  uint8_t attempts;
  uint32_t lastTryMs;
};

struct LoaderReply {
  bool   connected;
  bool   wroteAll;
  String response;
};
