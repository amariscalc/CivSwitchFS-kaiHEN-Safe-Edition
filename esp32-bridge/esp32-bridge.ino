/*
 * SWITCH2 SAFE - CivSwitch feeder bridge
 *
 * Air-gapped Wi-Fi AP for Switch / Switch 2 plus an automatic payload feeder.
 *
 * The console joins the AP, the CivSwitch "Remote JS Loader" (Gezine stock
 * core.js, port 9026) starts, and this firmware then installs the CivSwitchFS
 * persistence image by itself:
 *
 *   1. probe the loader with a one-line JS marker
 *   2. stream tools/persist-bootstrap.js (~206 KB) from flash
 *   3. stream the pristine Civ VII save template as four 400,000-char base64
 *      chunks, exactly like tools/persist-install.mjs does from a PC
 *   4. call installFromTemplate() so the console writes the trigger save
 *
 * After the console reboots and you pick "Load Game", CivSwitchFS runs from
 * the save. No PC, no serial, no PC-side script.
 *
 * The payloads are baked into payloads.h by tools/gen_payloads.py.
 *
 * Works on ESP32-S3 (16 MB flash). The baked payloads need ~1.75 MB of the
 * app partition, so a 4 MB WROOM build only fits with the payloads removed.
 *
 * Serial protocol stays compatible with CivSwitch-SerialBridge:
 *   SEND <ip> <port> <length>\n<payload bytes>   manual relay, \nEND\n reply
 *   STATUS / SCAN                                bridge state
 * New: FEED <ip>, AUTO ON|OFF, REARM
 */

#include <WiFi.h>
#include <WiFiClient.h>
#include <DNSServer.h>
#include <WebServer.h>
#include <esp_wifi.h>
#include <esp_netif.h>
#include <lwip/sockets.h>

#include "payloads.h"
#include "bridge_types.h"

// -- Config (change these if you want) --------------------------------
const char* AP_SSID     = "SWITCH2";
const char* AP_PASSWORD = "12345678";
const int   AP_CHANNEL  = 6;
const int   MAX_CLIENTS = 4;

IPAddress apIP(192, 168, 4, 1);
IPAddress gateway(192, 168, 4, 1);
IPAddress subnet(255, 255, 255, 0);

// Built-in LED pin. The LOLIN S2 Mini's onboard LED is on GPIO 15; GPIO 2 on
// most other boards (S3 dev boards, WROOM). -1 disables.
#if defined(CONFIG_IDF_TARGET_ESP32S2)
const int LED_PIN = 15;
#else
const int LED_PIN = 2;
#endif

// Loader + feed behaviour
const uint16_t LOADER_PORT        = 9026;
const uint32_t RETRY_MS           = 60000;   // between attempts for one console
// Pause probing for this long after any station joins/leaves. On the single-core
// S2 a blocking probe of one client starves another client's WPA2 handshake/DHCP
// (seen as "wrong password" / 2110-2215 on a second device). The loader isn't
// needed until the game is launched, so a short settle window costs nothing.
const uint32_t STA_SETTLE_MS      = 8000;
const int      MAX_ATTEMPTS       = 40;      // ~40 min: the Pico chat payload takes ~20
const size_t   CHUNK_B64          = 400000;  // bytes of base64 per loader message
const uint32_t BOOTSTRAP_TIMEOUT  = 60000;
const uint32_t CHUNK_TIMEOUT      = 180000;
const uint32_t INSTALL_TIMEOUT    = 600000;
const size_t   RESPONSE_TAIL      = 8192;

// -- DNS + HTTP (makes the Switch accept the network) -----------------
DNSServer dnsServer;
WebServer httpServer(80);

// -- Serial relay ------------------------------------------------------
String serialBuf = "";

// -- LED state ---------------------------------------------------------
int lastClientCount = -1;
unsigned long lastBlinkTime = 0;
int blinkPhase = 0;

// Set whenever the station count changes; probing waits STA_SETTLE_MS after it.
static uint32_t gLastStaChangeMs = 0;

// -- Feeder state ------------------------------------------------------
static Tracked gTracked[MAX_CLIENTS];
static portMUX_TYPE gMux = portMUX_INITIALIZER_UNLOCKED;

static volatile FeedPhase gPhase   = FP_IDLE;
static volatile uint32_t  gSent    = 0;
static volatile uint32_t  gTotal   = 0;
static volatile bool      gAuto    = true;
static char gFeedIp[16]            = "";
static char gStep[64]              = "idle";
static char gResult[96]            = "";
static char gLogBuf[8192];                     // ring, guarded by gMux
static size_t gLogLen              = 0;

static void logCopy(char* dst, size_t capacity) {
  if (!capacity) return;
  portENTER_CRITICAL(&gMux);
  size_t take = gLogLen < capacity - 1 ? gLogLen : capacity - 1;
  memcpy(dst, gLogBuf + (gLogLen - take), take);
  dst[take] = 0;
  portEXIT_CRITICAL(&gMux);
}

// ---------------------------------------------------------------------
// Logging
// ---------------------------------------------------------------------
static void addLogLine(const char* line) {
  Serial.println(line);
  size_t n = strlen(line);
  portENTER_CRITICAL(&gMux);
  if (n + 1 >= sizeof(gLogBuf)) {
    memcpy(gLogBuf, line + n + 1 - sizeof(gLogBuf), sizeof(gLogBuf) - 1);
    gLogLen = sizeof(gLogBuf) - 1;
  } else {
    if (gLogLen + n + 1 > sizeof(gLogBuf)) {
      size_t drop = gLogLen + n + 1 - sizeof(gLogBuf);
      memmove(gLogBuf, gLogBuf + drop, gLogLen - drop);
      gLogLen -= drop;
    }
    memcpy(gLogBuf + gLogLen, line, n);
    gLogLen += n;
    gLogBuf[gLogLen++] = '\n';
  }
  gLogBuf[gLogLen] = 0;
  portEXIT_CRITICAL(&gMux);
}

static void setStep(const char* step) {
  portENTER_CRITICAL(&gMux);
  strncpy(gStep, step, sizeof(gStep) - 1);
  gStep[sizeof(gStep) - 1] = 0;
  portEXIT_CRITICAL(&gMux);
  char line[96];
  snprintf(line, sizeof(line), "[FEED] %s", step);
  addLogLine(line);
}

// ---------------------------------------------------------------------
// Loader transport
// ---------------------------------------------------------------------
static bool writeAll(WiFiClient& client, const char* data, size_t len) {
  size_t at = 0;
  while (at < len) {
    size_t part = len - at;
    if (part > 4096) part = 4096;
    size_t wrote = client.write((const uint8_t*)data + at, part);
    if (!wrote) return false;
    at += wrote;
    gSent += wrote;
    delay(0);
  }
  return true;
}

static LoaderReply loaderRun(const char* ip,
                             const char* p1, size_t n1,
                             const char* p2, size_t n2,
                             const char* p3, size_t n3,
                             uint32_t timeoutMs) {
  LoaderReply reply;
  reply.connected = false;
  reply.wroteAll = false;

  WiFiClient client;
  // Short connect timeout so a failed probe never freezes loop() for seconds.
  // Critical on the single-core ESP32-S2, where loop() and the Wi-Fi/LwIP stack
  // share one core: a multi-second block here starves DHCP and the console's
  // connectivity check while a client is mid-join.
  if (!client.connect(ip, LOADER_PORT, 800)) {
    reply.response = "connect failed";
    return reply;
  }
  reply.connected = true;

  bool ok = writeAll(client, p1, n1);
  if (ok && n2) ok = writeAll(client, p2, n2);
  if (ok && n3) ok = writeAll(client, p3, n3);
  reply.wroteAll = ok;
  if (!ok) {
    client.stop();
    reply.response = "write failed";
    return reply;
  }
  client.flush();

  // TCP half-close: the loader executes when its read hits EOF.
  int fd = client.fd();
  if (fd >= 0) ::shutdown(fd, SHUT_WR);

  uint32_t deadline = millis() + timeoutMs;
  String tail;
  while ((int32_t)(millis() - deadline) < 0) {
    while (client.available()) {
      char ch = (char)client.read();
      tail += ch;
      if (tail.length() > RESPONSE_TAIL)
        tail.remove(0, tail.length() - RESPONSE_TAIL);
    }
    if (!client.connected() && !client.available()) break;
    delay(10);
  }
  client.stop();
  reply.response = tail;
  return reply;
}

static bool replyFailed(const LoaderReply& r) {
  return r.response.indexOf("Installation failed:") >= 0 ||
         r.response.indexOf("Error in payload") >= 0;
}

// ---------------------------------------------------------------------
// Installer sequence (mirrors tools/persist-install.mjs)
// ---------------------------------------------------------------------
static String buildBootstrapHead() {
  return String("(async function(){try{await log(\"Bootstrap eval started.\");");
}

static String buildBootstrapTail() {
  return String(
      "\nawait log(\"Installer ready.\");"
      "}catch(error){await log(\"Installation failed: \"+"
      "String(error&&error.message?error.message:error));}})()");
}

static String buildInstallMessage() {
  return String(
      "(async function(){try{"
      "await window.__cfsPersistInstaller.installFromTemplate();"
      "await log(\"Installed. Restart the game, then open Load Game menu.\");"
      "}catch(error){await log(\"Installation failed: \"+"
      "String(error&&error.message?error.message:error));"
      "}finally{window.__cfsPersistInstaller.dispose();"
      "delete window.__cfsPersistInstaller;}})()");
}

static bool installOnConsole(const char* ip) {
  char token[40];
  snprintf(token, sizeof(token), "esp32-%08X", (unsigned)random());

  const size_t chunks =
      (kSaveTemplateB64Len + CHUNK_B64 - 1) / CHUNK_B64;
  gTotal = kPersistBootstrapJsLen + kSaveTemplateB64Len;
  gSent = 0;

  // 1. Bootstrap
  setStep("sending bootstrap (206 KB)");
  String head = buildBootstrapHead();
  String tail = buildBootstrapTail();
  LoaderReply r = loaderRun(ip,
                            head.c_str(), head.length(),
                            kPersistBootstrapJs, kPersistBootstrapJsLen,
                            tail.c_str(), tail.length(),
                            BOOTSTRAP_TIMEOUT);
  if (!r.connected) {
    setStep("bootstrap: no loader");
    return false;
  }
  if (replyFailed(r)) {
    setStep("bootstrap: payload rejected");
    return false;
  }
  if (r.response.indexOf("Installer ready.") < 0) {
    setStep("bootstrap: no installer ack");
    return false;
  }

  // 2. Template chunks
  for (size_t index = 0; index < chunks; index++) {
    size_t off = index * CHUNK_B64;
    size_t len = kSaveTemplateB64Len - off;
    if (len > CHUNK_B64) len = CHUNK_B64;

    char step[64];
    snprintf(step, sizeof(step), "template chunk %u/%u",
             (unsigned)(index + 1), (unsigned)chunks);
    setStep(step);

    String chunkHead = String("(async function(){try{") +
        "await window.__cfsPersistInstaller.stageChunk(\"" + token +
        "\"," + String((unsigned)(index + 1)) + "," +
        String((unsigned)off) + ",\"";
    String chunkTail = String("\");await log(\"Template ") +
        String((unsigned)(index + 1)) + "/" +
        String((unsigned)chunks) + " received.\");"
        "}catch(error){await log(\"Installation failed: \"+"
        "String(error&&error.message?error.message:error));}})()";

    r = loaderRun(ip,
                  chunkHead.c_str(), chunkHead.length(),
                  kSaveTemplateB64 + off, len,
                  chunkTail.c_str(), chunkTail.length(),
                  CHUNK_TIMEOUT);
    if (!r.connected || replyFailed(r)) {
      setStep("template chunk failed");
      return false;
    }
  }

  // 3. Install + commit
  setStep("installing save (write + commit)");
  String install = buildInstallMessage();
  r = loaderRun(ip, install.c_str(), install.length(), nullptr, 0,
                nullptr, 0, INSTALL_TIMEOUT);
  if (!r.connected || replyFailed(r)) {
    setStep("install failed");
    return false;
  }
  if (r.response.indexOf("Installed. Restart the game") < 0) {
    setStep("install: no completion line");
    return false;
  }
  return true;
}

static void feedTask(void* arg) {
  Tracked* target = (Tracked*)arg;
  char ip[16];
  strncpy(ip, gFeedIp, sizeof(ip) - 1);
  ip[sizeof(ip) - 1] = 0;

  bool ok = installOnConsole(ip);

  portENTER_CRITICAL(&gMux);
  gPhase = ok ? FP_SUCCESS : FP_FAILED;
  strncpy(gResult, ok ? "installed - reboot the console, then Load Game"
                      : "failed - see log", sizeof(gResult) - 1);
  gResult[sizeof(gResult) - 1] = 0;
  if (target) {
    target->attempts++;
    target->lastTryMs = millis();
    if (ok) target->fed = true;
  }
  portEXIT_CRITICAL(&gMux);

  addLogLine(ok ? "[FEED] DONE: persistent image installed"
                : "[FEED] DONE: failure");
  vTaskDelete(nullptr);
}

static void startFeed(const char* ip, Tracked* target) {
  portENTER_CRITICAL(&gMux);
  gPhase = FP_FEED;
  gSent = 0;
  gResult[0] = 0;
  strncpy(gFeedIp, ip, sizeof(gFeedIp) - 1);
  gFeedIp[sizeof(gFeedIp) - 1] = 0;
  portEXIT_CRITICAL(&gMux);

  char line[72];
  snprintf(line, sizeof(line), "[FEED] new console %s, starting install", ip);
  addLogLine(line);

  xTaskCreatePinnedToCore(feedTask, "cfsFeed", 12288, target, 1,
                          nullptr, 0);
}

// ---------------------------------------------------------------------
// Console discovery
// ---------------------------------------------------------------------
static Tracked* trackedFor(const uint8_t* mac) {
  for (int i = 0; i < MAX_CLIENTS; i++) {
    if (gTracked[i].used && memcmp(gTracked[i].mac, mac, 6) == 0)
      return &gTracked[i];
  }
  for (int i = 0; i < MAX_CLIENTS; i++) {
    if (!gTracked[i].used) {
      memset(&gTracked[i], 0, sizeof(Tracked));
      gTracked[i].used = true;
      memcpy(gTracked[i].mac, mac, 6);
      return &gTracked[i];
    }
  }
  return nullptr;
}

static bool loaderAlive(const char* ip) {
  // Real eval, not a bare TCP connect: the loader counts an empty connection
  // as a bad one and rebuilds its listener after three of them.
  static const char kProbe[] =
      "(async function(){await log(\"esp32-probe\");})()";
  LoaderReply reply = loaderRun(ip, kProbe, strlen(kProbe),
                                nullptr, 0, nullptr, 0, 6000);
  return reply.connected && reply.wroteAll &&
         reply.response.indexOf("esp32-probe") >= 0;
}

static void probeClients() {
  if (gPhase == FP_FEED) return;
  if (WiFi.softAPgetStationNum() <= 0) return;
  // Let a just-joined (or just-left) station settle before probing, so the
  // blocking probe never collides with another device's handshake/DHCP.
  if (millis() - gLastStaChangeMs < STA_SETTLE_MS) return;

  wifi_sta_list_t sta;
  if (esp_wifi_ap_get_sta_list(&sta) != ESP_OK) return;

  esp_netif_t* netif = esp_netif_get_handle_from_ifkey("WIFI_AP_DEF");
  int probed = 0;

  for (int i = 0; i < sta.num && i < MAX_CLIENTS; i++) {
    Tracked* entry = trackedFor(sta.sta[i].mac);
    if (!entry || entry->fed || entry->attempts >= MAX_ATTEMPTS) continue;

    char ip[16] = "";
    if (netif) {
      esp_netif_pair_mac_ip_t pair;
      memset(&pair, 0, sizeof(pair));
      memcpy(pair.mac, sta.sta[i].mac, 6);
      if (esp_netif_dhcps_get_clients_by_mac(netif, 1, &pair) == ESP_OK &&
          pair.ip.addr != 0) {
        esp_ip4addr_ntoa(&pair.ip, ip, sizeof(ip));
      }
    }
    if (!ip[0]) {
      // No DHCP lease resolved yet: the client is still joining. Skip it this
      // cycle instead of forcing 192.168.4.2 and opening a blocking TCP connect
      // to it, which on the single-core S2 stalls the join itself. The gated
      // fallback below still covers a lease that never resolves.
      continue;
    }
    if (strcmp(entry->ip, ip) != 0) {
      strncpy(entry->ip, ip, sizeof(entry->ip) - 1);
      entry->ip[sizeof(entry->ip) - 1] = 0;
    }

    if (entry->attempts > 0 &&
        millis() - entry->lastTryMs < RETRY_MS) continue;

    probed++;
    if (loaderAlive(entry->ip)) {
      startFeed(entry->ip, entry);
      return;
    }
  }

  // No DHCP lease resolved at all: try the usual console address.
  if (probed == 0 && sta.num > 0) {
    static uint32_t lastFallback = 0;
    if (millis() - lastFallback > RETRY_MS) {
      lastFallback = millis();
      if (loaderAlive("192.168.4.2") && gPhase != FP_FEED) {
        Tracked* entry = trackedFor(sta.sta[0].mac);
        if (entry && !entry->fed && entry->attempts < MAX_ATTEMPTS) {
          strncpy(entry->ip, "192.168.4.2", sizeof(entry->ip) - 1);
          startFeed(entry->ip, entry);
        }
      }
    }
  }
}

// ---------------------------------------------------------------------
// Web UI
// ---------------------------------------------------------------------
static void handleHome() {
  String page = R"HTML(<!DOCTYPE html>
<html lang="en">
<head>
<meta charset="utf-8">
<meta name="viewport" content="width=device-width,initial-scale=1">
<title>SWITCH2 SAFE</title>
<style>
  :root { --red:#e60012; --ink:#1a1a1a; --muted:#6b6b6b; }
  * { box-sizing:border-box; }
  body {
    margin:0; min-height:100vh; display:grid; place-items:center;
    background:var(--red); color:var(--ink);
    font-family:"Segoe UI",system-ui,-apple-system,Arial,sans-serif;
    padding:24px;
  }
  .card {
    width:min(680px,100%); background:#fff; border-radius:28px;
    padding:34px 32px 28px; position:relative; overflow:hidden;
    box-shadow:0 24px 60px rgba(0,0,0,.28);
  }
  .card::before {
    content:""; position:absolute; inset:0 0 auto 0; height:10px;
    background:linear-gradient(90deg,#00c3e3 0 50%,var(--red) 50% 100%);
  }
  .joycons { display:flex; gap:14px; align-items:center; margin-bottom:18px; }
  .joycon { width:42px; height:64px; border-radius:20px; position:relative; }
  .joycon.left { background:#00c3e3; border-top-left-radius:20px; }
  .joycon.right { background:var(--red); }
  .joycon::after {
    content:""; position:absolute; width:12px; height:12px; border-radius:50%;
    background:rgba(255,255,255,.9); top:12px; left:15px;
  }
  h1 { margin:0; font-size:clamp(34px,8vw,58px); letter-spacing:-1.5px; line-height:1; }
  h1 span { color:var(--red); }
  .tag { margin:10px 0 0; color:var(--muted); font-size:16px; font-weight:600; }
  .rule { height:1px; background:#ececec; margin:26px 0; }
  .status { display:grid; grid-template-columns:repeat(auto-fit,minmax(150px,1fr)); gap:12px; }
  .stat { background:#f7f7f7; border-radius:14px; padding:14px 16px; }
  .stat b { display:block; font-size:12px; text-transform:uppercase; letter-spacing:.08em; color:var(--muted); margin-bottom:4px; }
  .stat span { font-size:17px; font-weight:700; }
  .feed { margin-top:18px; border:1px solid #ececec; border-radius:14px; padding:14px 16px; }
  .feed h2 { margin:0 0 10px; font-size:15px; text-transform:uppercase; letter-spacing:.08em; color:var(--muted); }
  .row { display:flex; gap:10px; flex-wrap:wrap; }
  .btn { border:0; border-radius:10px; padding:10px 14px; font-weight:700; cursor:pointer; background:#f0f0f0; color:var(--ink); }
  .btn.primary { background:var(--red); color:#fff; }
  .mono { font-family:Consolas,ui-monospace,monospace; font-size:12px; color:#333; background:#fafafa; border-radius:8px; padding:8px 10px; margin-top:10px; max-height:110px; overflow:auto; white-space:pre-wrap; }
  .warn {
    margin-top:18px; padding:14px 16px; border-radius:14px;
    background:#fff2f2; color:#9b0010; font-size:14px; font-weight:600;
    border:1px solid #ffd2d6;
  }
  footer { margin-top:24px; color:var(--muted); font-size:12px; display:flex; justify-content:space-between; gap:10px; flex-wrap:wrap; }
</style>
</head>
<body>
  <main class="card">
    <div class="joycons" aria-hidden="true">
      <div class="joycon left"></div><div class="joycon right"></div>
    </div>
    <h1>SWITCH2 <span>SAFE</span></h1>
    <p class="tag">Offline network and CivSwitch installer</p>
    <div class="rule"></div>
    <div class="status">
      <div class="stat"><b>Network</b><span>SWITCH2</span></div>
      <div class="stat"><b>Address</b><span>192.168.4.1</span></div>
      <div class="stat"><b>Consoles</b><span id="clients">%CLIENTS%</span></div>
    </div>
    <div class="feed">
      <h2>Persistent installer</h2>
      <div class="status">
        <div class="stat"><b>State</b><span id="state">%STATE%</span></div>
        <div class="stat"><b>Console</b><span id="cip">%IP%</span></div>
        <div class="stat"><b>Progress</b><span id="prog">%PROG%</span></div>
      </div>
      <div class="row" style="margin-top:12px">
        <button class="btn primary" id="feedBtn">Feed now</button>
        <button class="btn" id="autoBtn">Auto: %AUTO%</button>
        <button class="btn" id="rearmBtn">Re-arm</button>
      </div>
      <div class="mono" id="log">%LOG%</div>
    </div>
    <div class="warn">No internet path. Nintendo update and telemetry servers are blocked. Installer runs on the console's own loader; the console must not be powered off mid-write.</div>
    <footer><span>CivSwitch feeder bridge</span><span>Offline by design</span></footer>
  </main>
  <script>
    function fmt(s){ if(!s) return ""; return s; }
    async function tick(){
      try{
        const r = await fetch('/status.json', {cache:'no-store'});
        const s = await r.json();
        document.getElementById('clients').textContent = s.clients;
        document.getElementById('state').textContent = s.state;
        document.getElementById('cip').textContent = s.ip || '-';
        document.getElementById('prog').textContent = s.total ? (Math.floor(100*s.sent/s.total)+'%') : '-';
        document.getElementById('autoBtn').textContent = 'Auto: ' + (s.auto ? 'on' : 'off');
        document.getElementById('log').textContent = s.log || '';
      }catch(e){}
    }
    document.getElementById('feedBtn').onclick = () => fetch('/feed', {cache:'no-store'}).then(tick);
    document.getElementById('autoBtn').onclick = () => fetch('/auto', {cache:'no-store'}).then(tick);
    document.getElementById('rearmBtn').onclick = () => fetch('/rearm', {cache:'no-store'}).then(tick);
    setInterval(tick, 2000); tick();
  </script>
</body>
</html>)HTML";
  page.replace("%CLIENTS%", String(WiFi.softAPgetStationNum()));

  const char* phase = "idle";
  switch (gPhase) {
    case FP_FEED: phase = "installing"; break;
    case FP_SUCCESS: phase = "done"; break;
    case FP_FAILED: phase = "failed"; break;
    default: phase = "idle"; break;
  }
  page.replace("%STATE%", phase);
  page.replace("%IP%", gFeedIp);
  page.replace("%AUTO%", gAuto ? "on" : "off");
  long pct = gTotal ? (long)((gSent * 100) / gTotal) : 0;
  page.replace("%PROG%", gTotal ? (String(pct) + "%") : "-");
  char pageLog[4096];
  logCopy(pageLog, sizeof(pageLog));
  page.replace("%LOG%", pageLog);

  httpServer.sendHeader("Cache-Control", "no-store");
  httpServer.send(200, "text/html; charset=utf-8", page);
}

static String jsonEscape(const char* text) {
  String out;
  for (const char* p = text; *p; p++) {
    char c = *p;
    if (c == '"' || c == '\\') out += '\\';
    if ((unsigned char)c < 0x20) continue;
    out += c;
  }
  return out;
}

static void handleStatus() {
  const char* phase = "idle";
  switch (gPhase) {
    case FP_FEED: phase = "installing"; break;
    case FP_SUCCESS: phase = "done"; break;
    case FP_FAILED: phase = "failed"; break;
    default: phase = "idle"; break;
  }

  String body = "";
  body.reserve(1024);
  body += "{\"auto\":";
  body += gAuto ? "true" : "false";
  body += ",\"state\":\"";
  body += phase;
  body += "\",\"step\":\"";
  body += jsonEscape(gStep);
  body += "\",\"ip\":\"";
  body += jsonEscape(gFeedIp);
  body += "\",\"sent\":";
  body += String((unsigned)gSent);
  body += ",\"total\":";
  body += String((unsigned)gTotal);
  body += ",\"result\":\"";
  body += jsonEscape(gResult);
  body += "\",\"clients\":";
  body += String(WiFi.softAPgetStationNum());
  body += ",\"log\":\"";
  {
    char statusLog[4096];
    logCopy(statusLog, sizeof(statusLog));
    body += jsonEscape(statusLog);
  }
  body += "\"}";

  httpServer.sendHeader("Cache-Control", "no-store");
  httpServer.send(200, "application/json", body);
}

static void handleFeed() {
  if (gPhase == FP_FEED) {
    httpServer.send(200, "text/plain", "busy");
    return;
  }
  String ip = httpServer.arg("ip");
  if (!ip.length()) {
    // Prefer a live tracked console, else the usual address.
    for (int i = 0; i < MAX_CLIENTS; i++) {
      if (gTracked[i].used && !gTracked[i].fed && gTracked[i].ip[0]) {
        ip = gTracked[i].ip;
        break;
      }
    }
    if (!ip.length()) ip = "192.168.4.2";
  }
  Tracked* entry = nullptr;
  for (int i = 0; i < MAX_CLIENTS; i++) {
    if (gTracked[i].used && strcmp(gTracked[i].ip, ip.c_str()) == 0) {
      entry = &gTracked[i];
      break;
    }
  }
  startFeed(ip.c_str(), entry);
  httpServer.send(200, "text/plain", "started");
}

static void handleAuto() {
  gAuto = !gAuto;
  addLogLine(gAuto ? "[FEED] auto enabled" : "[FEED] auto disabled");
  httpServer.send(200, "text/plain", gAuto ? "on" : "off");
}

static void handleRearm() {
  portENTER_CRITICAL(&gMux);
  for (int i = 0; i < MAX_CLIENTS; i++) {
    gTracked[i].fed = false;
    gTracked[i].attempts = 0;
  }
  gPhase = FP_IDLE;
  portEXIT_CRITICAL(&gMux);
  addLogLine("[FEED] re-armed");
  httpServer.send(200, "text/plain", "re-armed");
}

static void handleLog() {
  char copy[4097];
  logCopy(copy, sizeof(copy));
  httpServer.send(200, "text/plain", copy);
}

// Nintendo connectivity-check handler.
// Adapted from 90DNS (GPL-2.0-or-later) via
// fernando-granco/switch2-homebrew (MIT).
static void handleHttp() {
  String host = httpServer.hostHeader();

  if (host == "conntest.nintendowifi.net") {
    httpServer.sendHeader("Cache-Control", "no-store");
    httpServer.sendHeader("X-Organization", "Nintendo");
    httpServer.send(200, "text/html",
      "<html><head><title>HTML Page</title></head>"
      "<body>This is test.html page</body></html>");
    return;
  }

  if (host == "ctest.cdn.nintendo.net" ||
      host == "ctest.p01.ctest.srv.nintendo.net" ||
      host == "ctest-dl-lp1.cdn.nintendo.net" ||
      host == "ctest-ul-lp1.cdn.nintendo.net" ||
      host == "api.p01.lp1.ctest.srv.nintendo.net" ||
      host == "api-ipv6.p01.lp1.ctest.srv.nintendo.net") {
    httpServer.sendHeader("Cache-Control", "no-store");
    httpServer.sendHeader("X-Organization", "Nintendo");
    httpServer.send(200, "text/plain", "ok");
    return;
  }

  if ((host == "192.168.4.1" || host.startsWith("192.168.4.1:") ||
       host == "switch2.local" || host == "switch2") &&
      (httpServer.uri() == "/" || httpServer.uri() == "/index.html")) {
    handleHome();
    return;
  }

  if (httpServer.uri() == "/favicon.ico") {
    httpServer.send(204, "text/plain", "");
    return;
  }

  httpServer.send(404, "text/plain", "");
}

// ---------------------------------------------------------------------
// Serial relay (unchanged protocol)
// ---------------------------------------------------------------------
static void relayPayload(const char* ip, int port, const uint8_t* payload,
                         int len) {
  Serial.printf("[RELAY] Connecting to %s:%d (%d bytes)...\n", ip, port, len);

  WiFiClient client;
  if (!client.connect(ip, port, 8000)) {
    Serial.println("[RELAY] ERROR: connection failed");
    Serial.println("\nEND");
    return;
  }

  client.write(payload, len);
  client.flush();

  int fd = client.fd();
  if (fd >= 0) ::shutdown(fd, SHUT_WR);

  Serial.println("[RELAY] Sent. Reading response...");
  unsigned long deadline = millis() + 120000;
  bool gotData = false;

  while (client.connected() && millis() < deadline) {
    while (client.available()) {
      char c = client.read();
      Serial.write(c);
      gotData = true;
      deadline = millis() + 5000;
    }
    delay(10);
  }

  client.stop();
  if (!gotData) Serial.println("[RELAY] (no response)");
  Serial.println("\nEND");
}

static void processSerialCommand(String& line) {
  line.trim();
  if (line.startsWith("SEND ")) {
    int i1 = 5;
    int i2 = line.indexOf(' ', i1);
    int i3 = line.indexOf(' ', i2 + 1);
    if (i2 < 0 || i3 < 0) {
      Serial.println("[ERROR] Usage: SEND <ip> <port> <length>");
      Serial.println("\nEND");
      return;
    }
    String ip = line.substring(i1, i2);
    int port = line.substring(i2 + 1, i3).toInt();
    int payloadLen = line.substring(i3 + 1).toInt();

    if (payloadLen <= 0 || payloadLen > 262144) {
      Serial.println("[ERROR] Invalid payload length");
      Serial.println("\nEND");
      return;
    }

    uint8_t* buf = (uint8_t*)malloc(payloadLen);
    if (!buf) {
      Serial.println("[ERROR] Out of memory");
      Serial.println("\nEND");
      return;
    }

    int received = 0;
    unsigned long timeout = millis() + 10000;
    while (received < payloadLen && millis() < timeout) {
      if (Serial.available()) {
        buf[received++] = Serial.read();
        timeout = millis() + 5000;
      }
    }

    if (received < payloadLen) {
      Serial.printf("[ERROR] Only got %d of %d bytes\n", received, payloadLen);
      Serial.println("\nEND");
      free(buf);
      return;
    }

    relayPayload(ip.c_str(), port, buf, payloadLen);
    free(buf);

  } else if (line == "STATUS") {
    Serial.printf("[STATUS] AP clients: %d\n", WiFi.softAPgetStationNum());
    Serial.printf("[STATUS] phase: %d, auto: %d, sent: %u/%u\n",
                  (int)gPhase, (int)gAuto, (unsigned)gSent, (unsigned)gTotal);
    Serial.println("\nEND");

  } else if (line == "SCAN") {
    wifi_sta_list_t staList;
    if (esp_wifi_ap_get_sta_list(&staList) == ESP_OK) {
      Serial.printf("[SCAN] %d clients\n", staList.num);
      for (int i = 0; i < staList.num; i++) {
        uint8_t* m = staList.sta[i].mac;
        Serial.printf("  %02X:%02X:%02X:%02X:%02X:%02X\n",
          m[0], m[1], m[2], m[3], m[4], m[5]);
      }
    }
    Serial.println("\nEND");

  } else if (line == "REARM") {
    handleRearm();
    Serial.println("\nEND");

  } else if (line.startsWith("FEED")) {
    startFeed("192.168.4.2", nullptr);
    Serial.println("\nEND");

  } else if (line == "AUTO ON" || line == "AUTO OFF") {
    gAuto = line.endsWith("ON");
    Serial.printf("[AUTO] %s\n", gAuto ? "on" : "off");
    Serial.println("\nEND");

  } else if (line.length() > 0) {
    Serial.println("[ERROR] Unknown command. Use: SEND, STATUS, SCAN, FEED, REARM, AUTO ON|OFF");
    Serial.println("\nEND");
  }
}

// ---------------------------------------------------------------------
// Lifecycle
// ---------------------------------------------------------------------
void setup() {
  Serial.begin(115200);
  Serial.setRxBufferSize(65536);

  if (LED_PIN >= 0) {
    pinMode(LED_PIN, OUTPUT);
    digitalWrite(LED_PIN, HIGH);
  }

  memset(gTracked, 0, sizeof(gTracked));

  WiFi.mode(WIFI_AP);
  WiFi.softAPConfig(apIP, gateway, subnet);

  bool ok = WiFi.softAP(AP_SSID, AP_PASSWORD, AP_CHANNEL, false, MAX_CLIENTS,
                        false, WIFI_AUTH_WPA2_PSK, WIFI_CIPHER_TYPE_CCMP);
  if (!ok) {
    Serial.println("[ERROR] Failed to start AP");
    while (true) {
      if (LED_PIN >= 0) digitalWrite(LED_PIN, !digitalRead(LED_PIN));
      delay(100);
    }
  }

  esp_wifi_set_ps(WIFI_PS_NONE);

  dnsServer.start(53, "*", apIP);

  httpServer.on("/status.json", handleStatus);
  httpServer.on("/feed", handleFeed);
  httpServer.on("/auto", handleAuto);
  httpServer.on("/rearm", handleRearm);
  httpServer.on("/log", handleLog);
  httpServer.onNotFound(handleHttp);
  httpServer.begin();

  Serial.println();
  Serial.println("========================================");
  Serial.println("  SWITCH2 SAFE - CivSwitch feeder");
  Serial.printf("  SSID:     %s\n", AP_SSID);
  Serial.printf("  Password: %s\n", AP_PASSWORD);
  Serial.printf("  AP IP:    %s\n", WiFi.softAPIP().toString().c_str());
  Serial.printf("  Payload:  bootstrap %u B, template %u B (base64)\n",
                (unsigned)kPersistBootstrapJsLen,
                (unsigned)kSaveTemplateB64Len);
  Serial.println("  Auto-feed: on (a console running the loader gets the");
  Serial.println("             CivSwitchFS persistent image automatically)");
  Serial.println("========================================");
  Serial.println();
}

void loop() {
  dnsServer.processNextRequest();
  httpServer.handleClient();

  while (Serial.available()) {
    char c = Serial.read();
    if (c == '\n') {
      processSerialCommand(serialBuf);
      serialBuf = "";
    } else {
      serialBuf += c;
    }
  }

  // Detect station changes first, so a new join starts the settle window before
  // probeClients() runs this iteration.
  int clients = WiFi.softAPgetStationNum();
  if (clients != lastClientCount) {
    lastClientCount = clients;
    gLastStaChangeMs = millis();
    Serial.printf("[INFO] Connected clients: %d\n", clients);
  }

  if (gAuto) probeClients();

  if (LED_PIN >= 0) updateLED(clients);
  delay(10);
}

void updateLED(int clients) {
  if (LED_PIN < 0) return;
  if (clients == 0) {
    digitalWrite(LED_PIN, HIGH);
    return;
  }

  unsigned long now = millis();
  int totalPhases = clients * 2 + 4;

  if (now - lastBlinkTime > 200) {
    lastBlinkTime = now;
    blinkPhase = (blinkPhase + 1) % totalPhases;

    if (blinkPhase < clients * 2) {
      digitalWrite(LED_PIN, blinkPhase % 2 == 0 ? HIGH : LOW);
    } else {
      digitalWrite(LED_PIN, LOW);
    }
  }
}
