-- FS25 RealFFB - Copyright (c) 2026 OptimusZuka. All rights reserved. See LICENSE.
-- FS25 Real FFB - Telemetria
-- Projeto FS25-RealFFB (OptimusZuka). Escrito de raiz para este projeto.
-- Envia dados do veiculo do jogador local para a app RealFFB por named pipe
-- (\\.\pipe\FS25RealFFB). Com a app ativa tambem passa o volante/pedais ao veiculo
-- conduzido e (opcional) desliga IA/GPS quando o condutor assume. Nao altera saves.
RealFFBTelemetry = {}

local PIPE = "\\\\.\\pipe\\FS25RealFFB"
local SEND_INTERVAL_MS = 8       -- ~120 Hz no maximo (limitado pelos FPS do jogo)
local IDLE_SEND_MS = 200       -- 0.19.2: sem veiculo conduzido (a pe, menus, pausa): sinal de vida abaixo dos 300 ms em que a app da a telemetria por perdida (500 fazia-a piscar)
local CONNECT_INTERVAL_MS = 2000 -- tenta (re)ligar a cada 2 s
-- 0.19.1 (issues #18/#20): os ficheiros de comandos eram lidos do disco em TODOS os frames, mesmo parado ou a pe
-- (picos de ate 6 ms no PerformanceGuard). Agora: ~60 Hz a conduzir com a ponte ativa (a direcao nao perde
-- resposta), 10 Hz a conduzir sem ponte, 2 Hz a pe/menus/pausa.
local READ_ACTIVE_MS = 16
local READ_IDLE_MS = 500

-- 0.19.1: registos de diagnostico desligados por defeito. Para os ligar: criar o ficheiro vazio
-- modSettings/FS25_RealFFB_debug.txt (lido uma vez ao carregar o mapa).
RealFFBDebug = false
local function dprint(s) if RealFFBDebug then print(s) end end

local st = { file = nil, t = 0, acc = 0, nextTry = 0, seq = 0, probed = nil }

local function isNum(v)
    return type(v) == "number" and v == v and v ~= math.huge and v ~= -math.huge
end

local function fmt(v)
    if isNum(v) then return string.format("%.4f", v) end
    return "nan"
end

local function clean(s)
    s = tostring(s or "")
    s = s:gsub("[|;,=\r\n]", " ")
    return s
end

local function try(fn)
    local ok, a, b, c = pcall(fn)
    if ok then return a, b, c end
    return nil
end

-- Posicao de cada roda no referencial do veiculo (x = esquerda, z = frente), calculada uma vez por
-- veiculo: serve para a app desenhar o veiculo visto de cima e saber que roda e qual (frente/tras,
-- esquerda/direita). Se a API nao responder, a roda vai sem posicao e a app usa a ordem da lista.
local wheelPosCache = { vehicle = nil, pos = {} }
local function wheelLocalPos(vehicle, w, i)
    if wheelPosCache.vehicle ~= vehicle then wheelPosCache.vehicle = vehicle; wheelPosCache.pos = {} end
    local c = wheelPosCache.pos[i]
    if c ~= nil then return c end
    c = ""
    local node = w.repr or w.driveNode or w.node
    if node == nil and type(w.physics) == "table" then node = w.physics.repr or w.physics.node end
    if node ~= nil and vehicle.rootNode ~= nil and getWorldTranslation ~= nil and worldToLocal ~= nil then
        local ok, lx, _, lz = pcall(function()
            local x, y, z = getWorldTranslation(node)
            return worldToLocal(vehicle.rootNode, x, y, z)
        end)
        if ok and type(lx) == "number" and type(lz) == "number" then
            c = string.format("%.2f,%.2f", lx, lz)
        end
    end
    wheelPosCache.pos[i] = c
    return c
end

local function wheelValue(w, key)
    local v = w[key]
    if v == nil and type(w.physics) == "table" then v = w.physics[key] end
    return v
end

-- 0.12: como a direcao do veiculo funciona na vida real (para a "centragem realista" da app).
-- cat = categoria da loja (TRACTORSL, TRUCKS, WHEELLOADERVEHICLES...), art = direcao articulada,
-- crawl = rastos. Calculado uma vez por veiculo.
local steerInfoCache = { vehicle = nil, text = "" }
-- 0.18: FS25's OWN force-feedback output (Drivable:onUpdate). With the wheel hidden by HidHide the game finds no
-- force-feedback device, so its formula never runs. A stand-in "device" is handed to the vehicle: the game then
-- calls stand-in:setForceFeedback(axis, force, targetState) every frame with its own numbers, which go to the app.
-- Only when the game has no real force-feedback device of its own (a real one is never replaced). Intensity 1 =
-- the game's formula at 100 %; the app applies its own limits.
local ffProxy = { setForceFeedback = function(self, axis, force, target) st.ffCap = { f = force, x = target, t = st.t } end }
local function gameFfb(vehicle, steer)
    local spec = vehicle.spec_drivable
    if spec == nil or type(spec.forceFeedback) ~= "table" then return nil end
    local ff = spec.forceFeedback
    if ff.isActive and ff.device ~= ffProxy then return nil end
    if not ff.isActive then ff.isActive = true; ff.device = ffProxy; ff.axisIndex = 0 end
    ff.intensity = 1
    local c = st.ffCap
    if c ~= nil and st.t - c.t < 0.25 then return "gff=" .. fmt(c.f) .. "," .. fmt(c.x) .. ",1" end
    -- The game did not call the stand-in this frame (its steering action resets the device each time a
    -- keyboard/pad steering binding fires). Same formula, same inputs (Drivable.lua, FS25 1.x):
    if steer == nil or type(vehicle.getLastSpeed) ~= "function" then return "gff=0,0,0" end
    if type(vehicle.getIsPowered) == "function" and not vehicle:getIsPowered() then return "gff=0,0,0" end
    local lastSpeed = vehicle:getLastSpeed()
    local angleFactor = math.abs(steer)
    local speedForceFactor = math.max(math.min((lastSpeed - 2) / 15, 1), 0)
    local sgn = steer > 0 and 1 or (steer < 0 and -1 or 0)
    local targetState = steer - (0.2 * speedForceFactor) * sgn
    local force = math.max(math.abs(targetState) * 0.4, 0.25) * speedForceFactor * angleFactor * 2
    return "gff=" .. fmt(force) .. "," .. fmt(targetState) .. ",0"
end

-- 0.19.1: aspeto do veiculo para o desenho da app: marca, cor base escolhida na loja e tamanho.
-- O codigo do FS25 nao se pode ler: os nomes vem do FS22 e de mods do FS25, e cada acesso e protegido.
-- A cor vai tal como o jogo a guarda (linear, 0..1); a app converte. Sem cor, a app usa a marca ou o tipo.
local function rgbOf(v)
    if type(v) ~= "table" then return nil end
    local r, g, b = v[1], v[2], v[3]
    if r == nil then r, g, b = v.r, v.g, v.b end
    if isNum(r) and isNum(g) and isNum(b) then return r, g, b end
    return nil
end

local function lookInfo(vehicle)
    local out = {}
    local item = nil
    if g_storeManager ~= nil and type(g_storeManager.getItemByXMLFilename) == "function" and vehicle.configFileName ~= nil then
        item = try(function() return g_storeManager:getItemByXMLFilename(vehicle.configFileName) end)
    end
    if type(item) == "table" and item.brandIndex ~= nil and g_brandManager ~= nil and type(g_brandManager.getBrandByIndex) == "function" then
        local br = try(function() return g_brandManager:getBrandByIndex(item.brandIndex) end)
        if type(br) == "table" and br.name ~= nil then table.insert(out, "brand=" .. clean(br.name)) end
    end
    local r, g, b, src = nil, nil, nil, nil
    local cfg = type(vehicle.configurations) == "table" and vehicle.configurations.baseColor or nil
    if cfg ~= nil then
        if ConfigurationUtil ~= nil and type(ConfigurationUtil.getColorByConfigId) == "function" then
            local cr, cg, cb = try(function() return ConfigurationUtil.getColorByConfigId(vehicle, "baseColor", cfg) end)
            if isNum(cr) and isNum(cg) and isNum(cb) then r, g, b, src = cr, cg, cb, "cfg" end
        end
        if r == nil and type(item) == "table" and type(item.configurations) == "table" and type(item.configurations.baseColor) == "table" then
            local c = item.configurations.baseColor[cfg]
            if type(c) == "table" then
                local col = c.color
                if type(col) == "string" and g_brandColorManager ~= nil and type(g_brandColorManager.getBrandColorByName) == "function" then
                    col = try(function() return g_brandColorManager:getBrandColorByName(col) end)
                end
                local ir, ig, ib = rgbOf(col)
                if ir ~= nil then r, g, b, src = ir, ig, ib, "item" end
            end
        end
    end
    if r ~= nil then table.insert(out, string.format("col=%.4f,%.4f,%.4f,%s", r, g, b, src)) end
    local sz = vehicle.size
    if type(sz) == "table" and isNum(sz.width) and isNum(sz.length) then table.insert(out, "vsize=" .. fmt(sz.width) .. "," .. fmt(sz.length)) end
    return table.concat(out, "|")
end
RealFFBTelemetry.lookInfo = lookInfo   -- for the tests outside the game (tests/lua/look_test.lua)

local function steerInfo(vehicle)
    if steerInfoCache.vehicle == vehicle then return steerInfoCache.text end
    local cat = "?"
    if g_storeManager ~= nil and type(g_storeManager.getItemByXMLFilename) == "function" and vehicle.configFileName ~= nil then
        local item = try(function() return g_storeManager:getItemByXMLFilename(vehicle.configFileName) end)
        if type(item) == "table" and item.categoryName ~= nil then cat = tostring(item.categoryName) end
    end
    -- 0.13: a especializacao articulatedAxis existe em todos os tratores; so e articulado de verdade
    -- quando o veiculo define a junta (componentJoint). Antes todos os tratores apareciam "articulados".
    local aa = vehicle.spec_articulatedAxis
    local art = (type(aa) == "table" and aa.componentJoint ~= nil) and "1" or "0"
    local cr = vehicle.spec_crawlers
    local crawl = (type(cr) == "table" and type(cr.crawlers) == "table" and #cr.crawlers > 0) and "1" or "0"
    steerInfoCache.vehicle = vehicle
    steerInfoCache.text = "cat=" .. clean(cat) .. "|art=" .. art .. "|crawl=" .. crawl
    local lk = try(function() return lookInfo(vehicle) end)
    if type(lk) == "string" and lk ~= "" then steerInfoCache.text = steerInfoCache.text .. "|" .. lk end
    dprint("[RealFFB] aspeto: " .. tostring(lk))
    -- 0.17: ritmo a que o proprio jogo devolve a direcao ao centro (o que se sente ao largar a tecla).
    -- Os nomes dos campos ainda nao estao confirmados no FS25: procura-se por nome e regista-se o que existir.
    local rb, rbs, found = nil, nil, {}
    local function scan(tbl, where)
        if type(tbl) ~= "table" then return end
        for k, v in pairs(tbl) do
            local n = string.lower(tostring(k))
            if string.find(n, "rotateback", 1, true) or string.find(n, "rotback", 1, true) then
                table.insert(found, where .. "." .. tostring(k) .. "=" .. tostring(v))
                if type(v) == "number" and rb == nil then rb = v end
                if type(v) == "boolean" and rbs == nil then rbs = v end
            end
        end
    end
    try(function() scan(vehicle.spec_drivable, "drivable") end)
    try(function() scan(vehicle, "vehicle") end)
    if rb ~= nil then steerInfoCache.text = steerInfoCache.text .. "|rb=" .. fmt(rb) end
    if rbs ~= nil then steerInfoCache.text = steerInfoCache.text .. "|rbs=" .. (rbs and "1" or "0") end
    if isNum(vehicle.maxRotTime) then steerInfoCache.text = steerInfoCache.text .. "|rmax=" .. fmt(vehicle.maxRotTime) end
    if isNum(vehicle.minRotTime) then steerInfoCache.text = steerInfoCache.text .. "|rmin=" .. fmt(vehicle.minRotTime) end
    dprint("[RealFFB] direcao: " .. steerInfoCache.text .. " tipo=" .. tostring(vehicle.typeName))
    dprint("[RealFFB] regresso do jogo: " .. (#found > 0 and table.concat(found, " ") or "nenhum campo encontrado"))
    return steerInfoCache.text
end

-- 0.12: estado do motor. O jogo so diz "motor ligado" (getIsMotorStarted) e so da rotacoes depois
-- de acabar a sequencia de arranque (~2-3 s, o som do motor de arranque). Para a app sentir o motor de
-- arranque logo ao rodar a chave: 0 desligado, 1 ignicao, 2 a arrancar, 3 a trabalhar, -1 desconhecido.
local motorProbed = nil
local function motorState(vehicle)
    local ms = vehicle.spec_motorized
    if ms == nil then return -1 end
    if motorProbed ~= vehicle then
        motorProbed = vehicle
        dprint("[RealFFB] motor: getMotorState=" .. type(vehicle.getMotorState) .. " MotorState=" .. tostring(MotorState ~= nil)
            .. " motorStartDuration=" .. tostring(ms.motorStartDuration) .. " motorStartTime=" .. tostring(ms.motorStartTime))
    end
    if type(vehicle.getMotorState) == "function" and type(MotorState) == "table" then
        local s = try(function() return vehicle:getMotorState() end)
        if s ~= nil then
            if s == MotorState.STARTING then return 2 end
            if s == MotorState.ON then return 3 end
            if MotorState.IGNITION ~= nil and s == MotorState.IGNITION then return 1 end
            if s == MotorState.OFF then return 0 end
        end
    end
    -- recurso (API antiga): motor "ligado" mas ainda dentro do tempo de arranque
    local now = g_currentMission ~= nil and g_currentMission.time or nil
    if isNum(ms.motorStartTime) and isNum(now) and ms.isMotorStarted == true then
        if now < ms.motorStartTime then return 2 end
        return 3
    end
    return -1
end

local function currentVehicle()
    if g_currentMission == nil or g_localPlayer == nil then return nil end
    if type(g_localPlayer.getCurrentVehicle) ~= "function" then return nil end
    return try(function() return g_localPlayer:getCurrentVehicle() end)
end

-- 0.15: tipo de sessao. Num servidor dedicado (ou no jogo de outra pessoa) a fisica das rodas corre no
-- servidor: neste PC o contacto das rodas com o chao nao e calculado (vem sempre "falso") e a velocidade
-- chega aos degraus pela rede. A app precisa de saber para nao concluir "veiculo no ar".
-- sp = jogo local; host = este PC e o servidor; client = ligado a um servidor.
local function sessionKind()
    local mi = g_currentMission
    local mp = false
    if mi ~= nil and type(mi.missionDynamicInfo) == "table" then mp = mi.missionDynamicInfo.isMultiplayer == true end
    if not mp then return "sp" end
    if g_server ~= nil then return "host" end
    return "client"
end

local function isPaused()
    if g_currentMission == nil or g_currentMission.isPaused == true then return true end
    if g_gui ~= nil and type(g_gui.getIsGuiVisible) == "function" then
        if try(function() return g_gui:getIsGuiVisible() end) == true then return true end
    end
    return false
end

local function steeringInput(vehicle)
    local rt = vehicle.rotatedTime
    if not isNum(rt) then return nil end
    if rt >= 0 and isNum(vehicle.maxRotTime) and vehicle.maxRotTime ~= 0 then
        return rt / vehicle.maxRotTime
    end
    if rt < 0 and isNum(vehicle.minRotTime) and vehicle.minRotTime ~= 0 then
        return -rt / vehicle.minRotTime
    end
    return nil
end

local function groundName(w)
    local p = w.physics
    if type(p) ~= "table" then return "na" end
    if p.hasGroundContact ~= true then return "air" end
    if p.hasWaterContact == true then return "water" end
    if p.hasSnowContact == true then return "snow" end
    if WheelsUtil == nil or type(WheelsUtil.getGroundType) ~= "function"
        or FieldGroundType == nil or WheelContactType == nil then return "na" end
    if p.densityType == nil or p.contact == nil or not isNum(p.groundDepth) then return "na" end
    local g = try(function()
        return WheelsUtil.getGroundType(p.densityType ~= FieldGroundType.NONE,
            p.contact ~= WheelContactType.GROUND, p.groundDepth)
    end)
    if g == nil then return "na" end
    if g == WheelsUtil.GROUND_ROAD then return "road" end
    if g == WheelsUtil.GROUND_FIELD then return "field" end
    if g == WheelsUtil.GROUND_HARD_TERRAIN then return "hard" end
    if g == WheelsUtil.GROUND_SOFT_TERRAIN then return "soft" end
    return "other"
end

-- Regista no log.txt que campos existem neste veiculo (para validar dados reais).
-- Desligado por omissao: ligar com RealFFB_DEBUG_PROBE = true so para desenvolvimento.
local RealFFB_DEBUG_PROBE = false
local function probe(vehicle)
    local function keys(t)
        if type(t) ~= "table" then return "(nil)" end
        local out = {}
        for k, v in pairs(t) do
            if type(v) ~= "function" and type(v) ~= "table" then
                table.insert(out, tostring(k) .. ":" .. type(v))
            elseif type(v) == "table" then
                table.insert(out, tostring(k) .. ":table")
            end
        end
        table.sort(out)
        return table.concat(out, " ")
    end
    dprint("[RealFFB] veiculo: " .. tostring(try(function() return vehicle:getFullName() end)))
    dprint("[RealFFB] rotatedTime=" .. tostring(vehicle.rotatedTime) .. " maxRotTime=" .. tostring(vehicle.maxRotTime)
        .. " minRotTime=" .. tostring(vehicle.minRotTime) .. " movingDirection=" .. tostring(vehicle.movingDirection))
    dprint("[RealFFB] getTotalMass=" .. tostring(type(vehicle.getTotalMass)) .. " getLastSpeed=" .. tostring(type(vehicle.getLastSpeed)))
    local spec = vehicle.spec_wheels
    if spec ~= nil and type(spec.wheels) == "table" and spec.wheels[1] ~= nil then
        local w = spec.wheels[1]
        dprint("[RealFFB] wheel[1]: " .. keys(w))
        dprint("[RealFFB] wheel[1].physics: " .. keys(w.physics))
        local ni = w.netInfo or (type(w.physics) == "table" and w.physics.netInfo)
        dprint("[RealFFB] wheel[1].netInfo: " .. keys(ni))
    else
        dprint("[RealFFB] veiculo sem spec_wheels")
    end
end


-- ------------------------------------------------------------------ ponte de comandos
-- A app RealFFB tem a base Fanatec em exclusivo (para o FFB). Por isso o jogo recebe
-- direcao e pedais daqui: a cada frame le-se uma linha de \\.\pipe\FS25RealFFB_In.
local PIPE_IN = "\\\\.\\pipe\\FS25RealFFB_In"
local inp = { active = false, steer = 0, thr = 0, brk = 0, clu = 0, cluSeen = false, seq = -1, lastSeq = -1, lastChange = 0, probed = nil, mode = "", follow = false, takeover = false, lastStop = -100000 }

local diag = { ok = 0, fail = 0, bad = 0, nextPrint = 5000, prints = 0, lastLine = "", sent = 0, frames = 0, t0 = 0 }

local inputPath = nil

local function getInputPath()
    if inputPath ~= nil then return inputPath end
    local dir = g_modSettingsDirectory
    if type(dir) ~= "string" and type(getUserProfileAppPath) == "function" then
        dir = getUserProfileAppPath() .. "modSettings/"
    end
    if type(dir) ~= "string" then return nil end
    if string.sub(dir, -1) ~= "/" and string.sub(dir, -1) ~= "\\" then dir = dir .. "/" end
    inputPath = dir .. "FS25_RealFFB_input.xml"
    dprint("[RealFFB] ponte: ficheiro de comandos " .. inputPath)
    return inputPath
end

-- 0.18: estado dos botoes do volante escondido (router experimental), ao lado do ficheiro de comandos
local buttonsPath = nil
local function getButtonsPath()
    if buttonsPath ~= nil then return buttonsPath end
    local p = getInputPath()
    if p == nil then return nil end
    buttonsPath = string.gsub(p, "FS25_RealFFB_input%.xml$", "FS25_RealFFB_buttons.xml")
    return buttonsPath
end

-- Le os comandos que a app escreve (direcao, pedais) com a API XML do jogo.
local function readInput(nowMs)
    if RealFFBDebug and nowMs >= diag.nextPrint and diag.prints < 12 then
        diag.nextPrint = nowMs + 5000
        diag.prints = diag.prints + 1
        dprint(string.format("[RealFFB] ponte: lidas %d, falhadas %d, invalidas %d, ativa %s, dir %.2f acel %.2f trav %.2f %s",
            diag.ok, diag.fail, diag.bad, tostring(inp.active), inp.steer, inp.thr, inp.brk, diag.lastLine))
        -- medicao: frames do jogo e envios para a app por segundo (para encontrar o limite de ~20 Hz)
        local secs = (nowMs - diag.t0) / 1000
        if secs > 0 then
            dprint(string.format("[RealFFB] ritmo: %.1f frames/s, %.1f envios/s", diag.frames / secs, diag.sent / secs))
        end
        diag.frames = 0; diag.sent = 0; diag.t0 = nowMs
    end
    -- Se uma leitura falhar (a app estava a substituir o ficheiro), mantem-se o ultimo valor;
    -- so se desliga se nao houver dados novos ha mais de 0,5 s. (Evita o volante a piscar.)
    if (nowMs - inp.lastChange) > 500 then inp.active = false end
    local path = getInputPath()
    if path == nil or (fileExists ~= nil and not fileExists(path)) then diag.fail = diag.fail + 1; return end
    local id = loadXMLFile("RealFFBInput", path)
    if id == nil or id == 0 then diag.fail = diag.fail + 1; return end
    local seq = getXMLInt(id, "i#q")
    local act = getXMLInt(id, "i#a")
    local s = getXMLFloat(id, "i#s")
    local th = getXMLFloat(id, "i#t")
    local br = getXMLFloat(id, "i#b")
    local cl = getXMLFloat(id, "i#c")
    local fo = getXMLInt(id, "i#f")
    local ov = getXMLInt(id, "i#o")
    delete(id)
    if seq == nil or s == nil then diag.bad = diag.bad + 1; diag.lastLine = "xml incompleto"; return end
    diag.ok = diag.ok + 1
    diag.lastLine = ""
    if seq ~= inp.lastSeq then inp.lastSeq = seq; inp.lastChange = nowMs end
    inp.active = act == 1 and (nowMs - inp.lastChange) < 500
    inp.steer = s
    inp.thr = th or 0
    inp.brk = br or 0
    inp.clu = cl or 0
    inp.follow = fo == 1
    inp.takeover = ov == 1
end

-- ------------------------------------------------------------------ conducao automatica (0.11)
-- 1 = trabalhador de IA (inclui Courseplay/AutoDrive), 2 = GPS do jogo (AIAutomaticSteering), 0 = jogador.
local autoProbed = nil
local function autoSteerMode(vehicle)
    if autoProbed ~= vehicle then
        autoProbed = vehicle
        local sp = vehicle.spec_aiAutomaticSteering
        dprint("[RealFFB] auto: getIsAIActive=" .. type(vehicle.getIsAIActive)
            .. " getAIAutomaticSteeringState=" .. type(vehicle.getAIAutomaticSteeringState)
            .. " spec_aiAutomaticSteering=" .. tostring(sp ~= nil)
            .. " AutoDrive=" .. tostring(vehicle.ad ~= nil))
    end
    if type(vehicle.getIsAIActive) == "function" and try(function() return vehicle:getIsAIActive() end) == true then
        return 1
    end
    local ad = vehicle.ad
    if type(ad) == "table" and type(ad.stateModule) == "table" and type(ad.stateModule.isActive) == "function" then
        if try(function() return ad.stateModule:isActive() end) == true then return 1 end
    end
    if type(vehicle.getAIAutomaticSteeringState) == "function" and AIAutomaticSteering ~= nil
        and type(AIAutomaticSteering.STATE) == "table" and AIAutomaticSteering.STATE.ACTIVE ~= nil then
        if try(function() return vehicle:getAIAutomaticSteeringState() end) == AIAutomaticSteering.STATE.ACTIVE then return 2 end
    else
        local sp = vehicle.spec_aiAutomaticSteering
        if type(sp) == "table" and sp.steeringEnabled == true and sp.steeringFieldCourse ~= nil then return 2 end
    end
    return 0
end

-- 0.11.1: o condutor segurou/virou o volante enquanto a IA ou o GPS conduzia -> devolver-lhe o trator.
-- IA (e Courseplay): para o trabalho, como a tecla de dispensar o trabalhador. AutoDrive: para.
-- GPS: desliga a direcao automatica. No maximo uma tentativa por segundo.
local function takeOver(vehicle, mode, nowMs)
    if nowMs - inp.lastStop < 1000 then return end
    inp.lastStop = nowMs
    if mode == 1 then
        local ok = false
        if type(vehicle.stopCurrentAIJob) == "function" and type(vehicle.getIsAIActive) == "function"
            and try(function() return vehicle:getIsAIActive() end) == true then
            local msg = nil
            if AIMessageSuccessStoppedByUser ~= nil and type(AIMessageSuccessStoppedByUser.new) == "function" then
                msg = try(function() return AIMessageSuccessStoppedByUser.new() end)
            end
            ok = pcall(vehicle.stopCurrentAIJob, vehicle, msg)
        end
        if not ok and type(vehicle.ad) == "table" and type(vehicle.stopAutoDrive) == "function" then
            ok = pcall(vehicle.stopAutoDrive, vehicle)
        end
        dprint("[RealFFB] condutor assumiu: parar IA -> " .. tostring(ok))
    elseif mode == 2 then
        local ok = false
        if type(vehicle.setAIAutomaticSteeringEnabled) == "function" then
            ok = pcall(vehicle.setAIAutomaticSteeringEnabled, vehicle, false)
        end
        dprint("[RealFFB] condutor assumiu: desligar GPS -> " .. tostring(ok))
    end
end

local function probeInput(vehicle)
    local spec = vehicle.spec_drivable
    local keys = {}
    if spec ~= nil and type(spec.lastInputValues) == "table" then
        for k, v in pairs(spec.lastInputValues) do table.insert(keys, tostring(k) .. ":" .. type(v)) end
    end
    table.sort(keys)
    dprint("[RealFFB] ponte: setSteeringInput=" .. type(vehicle.setSteeringInput)
        .. " setAccelerationPedalInput=" .. type(vehicle.setAccelerationPedalInput)
        .. " setBrakePedalInput=" .. type(vehicle.setBrakePedalInput)
        .. " spec_drivable=" .. tostring(spec ~= nil))
    dprint("[RealFFB] ponte: lastInputValues: " .. table.concat(keys, " "))
    -- 0.17.2: o que o jogo tem para a embraiagem (diagnostico)
    local ck = {}
    local mot = vehicle.spec_motorized
    if mot ~= nil then
        for k, v in pairs(mot) do
            if string.find(string.lower(tostring(k)), "clutch") then table.insert(ck, tostring(k) .. ":" .. type(v)) end
        end
    end
    table.sort(ck)
    dprint("[RealFFB] embraiagem: Motorized.actionEventClutch=" .. type(Motorized ~= nil and Motorized.actionEventClutch or nil)
        .. " setClutchPedalInput=" .. type(vehicle.setClutchPedalInput) .. " spec_motorized: " .. table.concat(ck, " "))
end

local function applyInput(vehicle)
    if not inp.active then return end
    local spec = vehicle.spec_drivable
    if spec == nil then return end
    if inp.probed ~= vehicle then inp.probed = vehicle; pcall(probeInput, vehicle) end
    -- Volante a seguir a conducao automatica (opcao da app): a direcao do volante e uma copia da
    -- do jogo, por isso nao se envia (o GPS desliga-se com mudancas grandes de direcao).
    -- IA: tambem nao se enviam pedais. GPS: os pedais continuam com o jogador.
    if inp.takeover then
        local m = autoSteerMode(vehicle)
        if m ~= 0 then takeOver(vehicle, m, st.t) end
    end
    -- 0.19: while the GPS / an AI worker steers, the GAME has authority over the steering, whether or not the
    -- physical wheel follows it (app option). The wheel's axis is not sent: a wheel that cannot keep up, or that
    -- is bumped, no longer switches the GPS off. Manual steering comes back only when the game reports the
    -- GPS / AI off. An explicit take-over (app option) is handled just above.
    local auto = autoSteerMode(vehicle)
    if auto ~= inp.lastAuthority then
        dprint("[RealFFB] direcao: autoridade " .. (auto == 0 and "condutor" or (auto == 1 and "IA (sem entradas do volante)" or "GPS (sem direcao do volante)"))
            .. " | seguir=" .. tostring(inp.follow) .. " assumir=" .. tostring(inp.takeover))
        inp.lastAuthority = auto
    end
    if auto == 1 then return end
    local cat = nil
    if InputDevice ~= nil and InputDevice.CATEGORY ~= nil then cat = InputDevice.CATEGORY.WHEEL end
    local liv = spec.lastInputValues
    if auto == 2 then
        -- GPS ativo: nao mexer na direcao
    elseif type(vehicle.setSteeringInput) == "function" then
        pcall(vehicle.setSteeringInput, vehicle, inp.steer, true, cat)
    elseif type(liv) == "table" then
        liv.axisSteer = inp.steer
        liv.axisSteerIsAnalog = true
        liv.axisSteerDeviceCategory = cat
    end
    if type(vehicle.setAccelerationPedalInput) == "function" then
        pcall(vehicle.setAccelerationPedalInput, vehicle, inp.thr)
    elseif type(liv) == "table" then
        liv.axisAccelerate = inp.thr
    end
    if type(vehicle.setBrakePedalInput) == "function" then
        pcall(vehicle.setBrakePedalInput, vehicle, inp.brk)
    elseif type(liv) == "table" then
        liv.axisBrake = inp.brk
    end
    -- 0.17.2: embraiagem. A app ja a enviava, mas o mod nunca a passava ao jogo (relato no GitHub: Moza R5,
    -- "a app le o pedal mas o jogo nao"). Usa o proprio tratamento do FS25 para a acao da embraiagem
    -- (o mesmo que corre quando o jogo le o pedal). So depois de o pedal se mexer pela primeira vez, para nao
    -- prender a embraiagem do teclado/comando de quem nao tem pedal de embraiagem.
    if inp.clu > 0.02 then inp.cluSeen = true end
    if inp.cluSeen and vehicle.spec_motorized ~= nil then
        if type(Motorized) == "table" and type(Motorized.actionEventClutch) == "function" then
            pcall(Motorized.actionEventClutch, vehicle, "AXIS_CLUTCH_VEHICLE", inp.clu, nil, true)
        elseif type(vehicle.setClutchPedalInput) == "function" then
            pcall(vehicle.setClutchPedalInput, vehicle, inp.clu)
        end
    end
end

function RealFFBTelemetry:buildLine()
    st.seq = st.seq + 1
    local parts = { "RFFB", "1", "seq=" .. st.seq, "t=" .. fmt(st.t) }
    if RealFFBInputRouter ~= nil then
        local ok, r = pcall(RealFFBInputRouter.telemetry)
        if ok and type(r) == "string" then table.insert(parts, r) end
    end
    local vehicle = currentVehicle()
    if vehicle == nil or isPaused() then
        table.insert(parts, "act=0")
        return table.concat(parts, "|")
    end
    table.insert(parts, "act=1")

    if st.probed ~= vehicle then
        st.probed = vehicle
        -- 0.16: lista de campos so em modo de desenvolvimento (enchia o log.txt do FS25 a cada veiculo)
        if RealFFB_DEBUG_PROBE then try(function() probe(vehicle) end) end
    end

    table.insert(parts, "veh=" .. clean(RealFFBTelemetry.vehicleName(vehicle) or "?"))
    -- tipo do veiculo (tractor, combine, car, truck...) para a app escolher o desenho
    table.insert(parts, "vtype=" .. clean(tostring(vehicle.typeName or "?")))
    local si = try(function() return steerInfo(vehicle) end)
    if si ~= nil and si ~= "" then table.insert(parts, si) end
    table.insert(parts, "ses=" .. tostring(try(function() return sessionKind() end) or "?"))
    if type(vehicle.getLastSpeed) == "function" then
        table.insert(parts, "spd=" .. fmt(try(function() return vehicle:getLastSpeed() end)))
    end
    if type(vehicle.getTotalMass) == "function" then
        table.insert(parts, "mass=" .. fmt(try(function() return vehicle:getTotalMass() end)))
    end
    table.insert(parts, "steer=" .. fmt(steeringInput(vehicle)))
    table.insert(parts, "auto=" .. tostring(autoSteerMode(vehicle)))
    table.insert(parts, "dir=" .. fmt(vehicle.movingDirection))
    local ms = vehicle.spec_motorized
    if ms ~= nil and ms.motor ~= nil then
        local motor = ms.motor
        local rpm = try(function() return motor:getLastModulatedMotorRpm() end)
        if not isNum(rpm) then rpm = try(function() return motor:getLastMotorRpm() end) end
        local load = try(function() return motor:getSmoothLoadPercentage() end)
        local on = false
        if type(vehicle.getIsMotorStarted) == "function" then on = try(function() return vehicle:getIsMotorStarted() end) == true end
        table.insert(parts, "rpm=" .. fmt(rpm))
        table.insert(parts, "load=" .. fmt(load))
        table.insert(parts, "eng=" .. (on and "1" or "0"))
        table.insert(parts, "mst=" .. tostring(try(function() return motorState(vehicle) end) or -1))
    end

    local node = vehicle.components ~= nil and vehicle.components[1] ~= nil and vehicle.components[1].node or nil
    if node ~= nil and node ~= 0 and (entityExists == nil or entityExists(node)) then
        if getLinearVelocity ~= nil and worldDirectionToLocal ~= nil then
            local x, y, z = try(function() return getLinearVelocity(node) end)
            if isNum(x) and isNum(y) and isNum(z) then
                local lx, ly, lz = worldDirectionToLocal(node, x, y, z)
                table.insert(parts, "vx=" .. fmt(lx)); table.insert(parts, "vy=" .. fmt(ly)); table.insert(parts, "vz=" .. fmt(lz))
            end
        end
        if getAngularVelocity ~= nil and worldDirectionToLocal ~= nil then
            local x, y, z = try(function() return getAngularVelocity(node) end)
            if isNum(x) and isNum(y) and isNum(z) then
                local lx, ly, lz = worldDirectionToLocal(node, x, y, z)
                table.insert(parts, "wx=" .. fmt(lx)); table.insert(parts, "wy=" .. fmt(ly)); table.insert(parts, "wz=" .. fmt(lz))
            end
        end
    end

    local wheels = {}
    local spec = vehicle.spec_wheels
    if spec ~= nil and type(spec.wheels) == "table" then
        for i, w in ipairs(spec.wheels) do
            if i > 16 then break end
            local contact = wheelValue(w, "hasGroundContact") == true and "1" or "0"
            local ni = w.netInfo or (type(w.physics) == "table" and w.physics.netInfo) or nil
            local susp = ni ~= nil and ni.y or nil
            local steer = wheelValue(w, "steeringAngle")
            local pos = wheelLocalPos(vehicle, w, i)
            if pos ~= "" then pos = "," .. pos end
            table.insert(wheels, contact .. "," .. groundName(w) .. "," .. fmt(susp) .. "," .. fmt(steer) .. pos)
        end
    end
    table.insert(parts, "w=" .. table.concat(wheels, ";"))
    -- 0.18 (prepared, not used for forces yet): tyre lateral slip and contact force per wheel, from the same engine
    -- calls the game's own VehicleDebug uses (FS22 source: getWheelShapeSlip(node, shape) -> longSlip, latSlip;
    -- getWheelShapeContactForce(node, shape)). Physics only exists on the server (single player = server). Every call
    -- is guarded; field "ts" is left out when anything is missing. Units/signs: to be validated in game.
    if spec ~= nil and type(spec.wheels) == "table" and type(getWheelShapeSlip) == "function" then
        local isServer = g_currentMission ~= nil and type(g_currentMission.getIsServer) == "function" and g_currentMission:getIsServer()
        if isServer then
            local ts = {}
            for i, w in ipairs(spec.wheels) do
                if i > 16 then break end
                local node, shape = wheelValue(w, "node"), wheelValue(w, "wheelShape")
                local lat, load = nil, nil
                if node ~= nil and shape ~= nil and wheelValue(w, "wheelShapeCreated") ~= false then
                    local ok, _, ls = pcall(getWheelShapeSlip, node, shape)
                    if ok then lat = ls end
                    if type(getWheelShapeContactForce) == "function" then
                        local ok2, f = pcall(getWheelShapeContactForce, node, shape)
                        if ok2 then load = f end
                    end
                end
                table.insert(ts, fmt(lat) .. "," .. fmt(load))
            end
            if #ts > 0 then table.insert(parts, "ts=" .. table.concat(ts, ";")) end
        end
    end
    local ws = RealFFBTelemetry.wheelSpin(vehicle)
    if ws ~= nil then table.insert(parts, "ws=" .. ws) end
    local wet = try(function() return g_currentMission.environment.weather:getGroundWetness() end)
    if isNum(wet) then table.insert(parts, "wet=" .. fmt(wet)) end
    local gff = try(function() return gameFfb(vehicle, inp.active and inp.steer or nil) end)
    if gff ~= nil then table.insert(parts, gff) end
    return table.concat(parts, "|")
end

function RealFFBTelemetry:close()
    if st.file ~= nil then
        local f = st.file
        st.file = nil
        pcall(function() f:close() end)
    end
end

function RealFFBTelemetry:tryConnect()
    -- O servidor da app aceita 1 cliente. Se a ligacao atual estiver viva, a abertura
    -- falha (pipe ocupado). Se a app foi reiniciada, abre-se a nova e troca-se.
    local f = io.open(PIPE, "w")
    if f ~= nil then
        self:close()
        st.file = f
        print("[RealFFB] ligado a app RealFFB")
    end
end

-- 0.19.2: while an AI worker drives, the game adds the worker's name to the vehicle's: "Fendt 942 Vario (Anna)". For the
-- app that was another vehicle, with its own forces and centering. Only that ending is removed: parentheses that are part
-- of the real name stay, and the name without a worker does not change, so saved profiles are kept.
function RealFFBTelemetry.vehicleName(vehicle)
    local full = try(function() return vehicle:getFullName() end)
    if type(full) ~= "string" then return full end
    local working = try(function() return vehicle:getIsAIActive() end) == true
    if working then
        -- the class function does not go through the AI specialization, so it gives the name without the worker
        local base = try(function() return Vehicle.getFullName(vehicle) end)
        if type(base) == "string" and base ~= "" and #full > #base and string.sub(full, 1, #base) == base
            and string.match(string.sub(full, #base + 1), "^%s*%b()%s*$") ~= nil then return base end
        -- the name seen on this same vehicle before the worker started
        local seen = st.names ~= nil and st.names[vehicle] or nil
        if seen ~= nil and string.sub(full, 1, #seen) == seen then return seen end
        return full
    end
    st.names = st.names or setmetatable({}, { __mode = "k" })
    st.names[vehicle] = full
    return full
end

-- Tyre forces: per wheel "axle speed (rad/s),radius (m),longitudinal slip,friction". Read only. Only where the
-- physics runs (single player / host); anything the game does not have is sent as "nan" or the field is left out.
function RealFFBTelemetry.wheelSpin(vehicle)
    local spec = vehicle.spec_wheels
    if spec == nil or type(spec.wheels) ~= "table" or type(getWheelShapeAxleSpeed) ~= "function" then return nil end
    if g_currentMission == nil or type(g_currentMission.getIsServer) ~= "function" or not g_currentMission:getIsServer() then return nil end
    local out, any = {}, false
    for i, w in ipairs(spec.wheels) do
        if i > 16 then break end
        local node, shape = wheelValue(w, "node"), wheelValue(w, "wheelShape")
        local speed, slip = nil, nil
        if node ~= nil and shape ~= nil and wheelValue(w, "wheelShapeCreated") ~= false then
            local ok, s = pcall(getWheelShapeAxleSpeed, node, shape)
            if ok and isNum(s) then speed = s; any = true end
            if type(getWheelShapeSlip) == "function" then
                local ok2, ls = pcall(getWheelShapeSlip, node, shape)
                if ok2 then slip = ls end
            end
        end
        table.insert(out, fmt(speed) .. "," .. fmt(wheelValue(w, "radius")) .. "," .. fmt(slip) .. "," .. fmt(wheelValue(w, "tireGroundFrictionCoeff")))
    end
    if not any then return nil end
    return table.concat(out, ";")
end

-- how long until the app's file is read again; 0.19.2: at once when the player gets into a vehicle
function RealFFBTelemetry.readNow(t, driving)
    local entered = driving and not st.wasDriving
    st.wasDriving = driving
    return entered or t >= (st.nextRead or 0)
end

function RealFFBTelemetry:update(dt)
    if g_dedicatedServer ~= nil then return end
    if not isNum(dt) or dt <= 0 then return end
    st.t = st.t + dt
    st.acc = st.acc + dt
    diag.frames = diag.frames + 1
    local driving = false
    pcall(function() driving = currentVehicle() ~= nil and not isPaused() end)
    -- 0.18 (experimental): wheel buttons through the game's own input objects (RealFFBInputRouter.lua)
    if RealFFBInputRouter ~= nil then
        local ok, err = pcall(RealFFBInputRouter.update, st.t, getButtonsPath(), driving)
        if not ok and not st.routerErr then st.routerErr = true; print("[RealFFB] router: " .. tostring(err)) end
    end
    pcall(function()
        -- 0.19.1: leitura do ficheiro de comandos limitada (ver READ_ACTIVE_MS); o ultimo valor continua a ser aplicado
        if RealFFBTelemetry.readNow(st.t, driving) then
            st.nextRead = st.t + ((driving and inp.active) and READ_ACTIVE_MS or (driving and 100 or READ_IDLE_MS))
            readInput(st.t)
        end
        local v = currentVehicle()
        if v ~= nil and not isPaused() then applyInput(v) end
    end)
    if st.t >= st.nextTry then
        st.nextTry = st.t + CONNECT_INTERVAL_MS
        self:tryConnect()
    end
    if st.acc < (driving and SEND_INTERVAL_MS or IDLE_SEND_MS) or st.file == nil then return end
    st.acc = 0
    local line = self:buildLine()
    local ok = pcall(function()
        local r1, r2 = st.file:write(line .. "\n")
        if r1 == false or r2 ~= nil then error(tostring(r2)) end
        st.file:flush()
        diag.sent = diag.sent + 1
    end)
    if not ok then self:close() end
end

function RealFFBTelemetry:deleteMap()
    self:close()
    if RealFFBInputRouter ~= nil then pcall(RealFFBInputRouter.reset) end
end

-- Diagnostico: procura no motor do jogo funcoes de force feedback acessiveis a mods.
local function probeEngineFFB()
    local pats = { "orceFeedback", "ForceFeed", "FFB", "ffb", "ibration", "umble", "aptic" }
    local function match(n)
        for _, p in ipairs(pats) do if string.find(n, p, 1, true) then return true end end
        return false
    end
    local found = {}
    for k, v in pairs(_G) do
        if type(k) == "string" then
            if type(v) == "function" and match(k) then
                table.insert(found, k)
            elseif type(v) == "table" and k ~= "_G" then
                local ok = pcall(function()
                    for k2, v2 in pairs(v) do
                        if type(k2) == "string" and match(k2) then
                            table.insert(found, k .. "." .. k2 .. ":" .. type(v2))
                        end
                    end
                end)
            end
        end
    end
    table.sort(found)
    dprint("[RealFFB] FFB-probe: " .. #found .. " nomes encontrados")
    local line = {}
    for i, n in ipairs(found) do
        table.insert(line, n)
        if #line == 12 or i == #found then
            dprint("[RealFFB] FFB-probe: " .. table.concat(line, " "))
            line = {}
        end
    end
end

function RealFFBTelemetry:loadMap(name)
    pcall(function()
        local p = getInputPath()
        if p ~= nil and fileExists ~= nil then
            local dp = string.gsub(p, "FS25_RealFFB_input%.xml$", "FS25_RealFFB_debug.txt")
            RealFFBDebug = fileExists(dp) == true
        end
    end)
    if RealFFBInputRouter ~= nil then RealFFBInputRouter.DEBUG = RealFFBDebug end
    print("[RealFFB] telemetry mod loaded" .. (RealFFBDebug and " (diagnostic logging ON: modSettings/FS25_RealFFB_debug.txt)" or ""))
    if RealFFBDebug then pcall(probeEngineFFB) end
end

addModEventListener(RealFFBTelemetry)
