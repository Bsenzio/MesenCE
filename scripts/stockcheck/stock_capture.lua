-- C3 stock capture harness (unmodified Mesen 2.1.1).
--   Mesen.exe --testRunner c3_capture.lua <rom> --enableStdout --doNotSaveSettings
-- Env: C3_RANGE=start,step,end and/or C3_EXTRA / C3_EXTRA2 comma lists,
--      or C3_FRAMES for a short list.  C3_OUT, C3_PREFIX.
-- Input is the same deterministic frame-count driver used by the fork
-- (D:\MesenHigh\scripts\deterministic_input.lua).
-- Records the PPU mask ($2001) in force at each captured frame, from CPU
-- writes (including mirrors).

local function inputForFrame(frame)
  local input = {
    a = false, b = false, select = false, start = false,
    up = false, down = false, left = false, right = false
  }
  if frame < 900 then
    if frame % 90 < 6 then input.start = true end
    if frame % 150 >= 70 and frame % 150 < 76 then input.a = true end
    if frame % 240 >= 200 and frame % 240 < 206 then input.down = true end
    if frame % 300 >= 260 and frame % 300 < 266 then input.right = true end
    if frame % 420 >= 380 and frame % 420 < 386 then input.b = true end
  else
    local t = frame - 900
    input.right = true
    input.b = true
    if t % 48 < 9 then input.a = true end
    if t % 640 >= 600 and t % 640 < 630 then input.left = true end
    if t % 640 >= 630 and t % 640 < 650 then input.up = true end
    if t > 3000 and t % 3000 >= 2990 then input.start = true end
  end
  return input
end

local function onInput()
  local state = emu.getState()
  local frame = state and state.frameCount or 0
  emu.setInput(inputForFrame(frame), 0)
end

emu.addEventCallback(onInput, emu.eventType.inputPolled)

local out = assert(os.getenv("C3_OUT"), "C3_OUT missing")
local prefix = os.getenv("C3_PREFIX") or "frame"
local function debug(msg)
  local path = os.getenv("C3_DEBUG")
  if path and #path > 0 then
    local f = io.open(path, "a")
    if f then f:write(msg .. "\n"); f:close() end
  end
end
debug("script start")

local rangeStart, rangeStep, rangeStop = 0, 0, -1
local rangeSpec = os.getenv("C3_RANGE")
if rangeSpec and #rangeSpec > 0 then
  local a, b, c = string.match(rangeSpec, "(%d+),(%d+),(%d+)")
  if a and b and c then
    rangeStart, rangeStep, rangeStop = tonumber(a), tonumber(b), tonumber(c)
  end
end
local function inRange(frame)
  return rangeStep > 0 and frame >= rangeStart and frame <= rangeStop
    and ((frame - rangeStart) % rangeStep) == 0
end

local multi = {}
local multiSpec = os.getenv("C3_MULTI")
if multiSpec and #multiSpec > 0 then
  for a, b in string.gmatch(multiSpec, "(%d+)%-(%d+)") do
    local lo, hi = tonumber(a), tonumber(b)
    if lo and hi and hi >= lo then
      multi[#multi + 1] = {lo, hi}
    end
  end
end
local function inMulti(frame)
  for i = 1, #multi do
    local r = multi[i]
    if frame >= r[1] and frame <= r[2] then return true end
  end
  return false
end

local wanted = {}
local remaining = 0
if rangeStep > 0 then
  remaining = math.floor((rangeStop - rangeStart) / rangeStep) + 1
elseif #multi > 0 then
  for i = 1, #multi do
    remaining = remaining + (multi[i][2] - multi[i][1] + 1)
  end
else
  local function addList(spec)
    for s in string.gmatch(spec or "", "([^,]+)") do
      local n = tonumber(s)
      if n then
        local k = tostring(math.floor(n))
        if not wanted[k] then
          wanted[k] = true
          remaining = remaining + 1
        end
      end
    end
  end
  addList(os.getenv("C3_EXTRA"))
  addList(os.getenv("C3_EXTRA2"))
  addList(os.getenv("C3_EXTRA3"))
  addList(os.getenv("C3_EXTRA4"))
  addList(os.getenv("C3_EXTRA5"))
  addList(os.getenv("C3_EXTRA6"))
  addList(os.getenv("C3_FRAMES"))
end
debug("frames read remaining=" .. remaining)
emu.log("C3 capture frames=" .. remaining .. " out=" .. out)

local mask = 0
local maskStart = 0
local writesFrame = 0
local changesFrame = 0
local lastMask = 0
emu.addMemoryCallback(function(address, value)
  if (address & 7) == 1 then
    mask = value & 0xFF
    writesFrame = writesFrame + 1
    if mask ~= lastMask then
      changesFrame = changesFrame + 1
      lastMask = mask
    end
  end
end, emu.callbackType.write, 0x2001, 0x3FFF, emu.cpuType.nes, emu.memType.nesMemory)

local side = assert(io.open(out .. "\\" .. prefix .. "_mask.tsv", "w"))
side:write("frame\tmaskStart\tmaskEnd\temphasis\tgrayscale\twritesFrame\tchangesFrame\n")

emu.addEventCallback(function()
  maskStart = mask
  writesFrame = 0
  changesFrame = 0
end, emu.eventType.startFrame)

emu.addEventCallback(function()
  local st = emu.getState()
  local frame = st.frameCount
  local k = tostring(frame)
  if inRange(frame) or inMulti(frame) or wanted[k] then
    local png = emu.takeScreenshot()
    local name = string.format("%s_%05d.png", prefix, frame)
    local f = assert(io.open(out .. "\\" .. name, "wb"))
    f:write(png)
    f:close()
    side:write(string.format("%d\t%d\t%d\t%d\t%d\t%d\t%d\n", frame,
      maskStart, mask, (maskStart >> 5) & 7, maskStart & 1,
      writesFrame, changesFrame))
    side:flush()
    wanted[k] = nil
    remaining = remaining - 1
    debug("shot " .. frame .. " remaining=" .. remaining)
    if remaining <= 0 then
      side:close()
      debug("capture complete")
      emu.log("C3 capture complete")
      emu.exit(0)
    end
  end
end, emu.eventType.endFrame)
