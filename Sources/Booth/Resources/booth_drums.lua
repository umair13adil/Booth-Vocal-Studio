ardour {
	["type"]    = "dsp",
	name        = "Booth Drums",
	category    = "Instrument",
	license     = "MIT",
	author      = "Booth",
	description = [[Synthesized drum kit used by the Booth app. No samples needed.
General MIDI mapping: 36 kick, 37 rim, 38/40 snare, 39 clap, 42/44 closed hat,
46 open hat, 41/43/45/47/48/50 toms, 49/57 crash, 51 ride.
Kits: 0 Dusty lo-fi, 1 808, 2 Tight pop, 3 Brushed.]]
}

function dsp_ioconfig ()
	return { { midi_in = 1, audio_in = 0, audio_out = 2 } }
end

function dsp_params ()
	return {
		{ ["type"] = "input", name = "Kit", min = 0, max = 3, default = 0, integer = true, enum = true,
		  scalepoints = { ["Dusty lo-fi"] = 0, ["808"] = 1, ["Tight pop"] = 2, ["Brushed"] = 3 } },
		{ ["type"] = "input", name = "Tone", min = 0, max = 1, default = 0.5 },
		{ ["type"] = "input", name = "Level", min = 0, max = 2, default = 1 },
	}
end

local rate = 48000
local voices = {}
local lp_l = 0
local crush_hold = 0
local crush_count = 0

-- per-kit settings: kick start/end freq, kick decay (s), snare noise decay,
-- hat decay, global brightness (one-pole lowpass coefficient scale), crush
local kits = {
	[0] = { kf0 = 140, kf1 = 48, kd = 0.38, sd = 0.16, st = 190, hd = 0.035, bright = 0.35, crush = 3, swing = 1 },
	[1] = { kf0 = 110, kf1 = 42, kd = 1.10, sd = 0.20, st = 230, hd = 0.045, bright = 0.85, crush = 1, swing = 0 },
	[2] = { kf0 = 190, kf1 = 58, kd = 0.28, sd = 0.13, st = 200, hd = 0.030, bright = 1.00, crush = 1, swing = 0 },
	[3] = { kf0 = 120, kf1 = 55, kd = 0.30, sd = 0.30, st = 170, hd = 0.090, bright = 0.45, crush = 1, swing = 0 },
}

function dsp_init (r)
	rate = r
end

local function note_kind (n)
	if n == 35 or n == 36 then return "kick" end
	if n == 37 then return "rim" end
	if n == 38 or n == 40 then return "snare" end
	if n == 39 then return "clap" end
	if n == 42 or n == 44 then return "chat" end
	if n == 46 then return "ohat" end
	if n == 49 or n == 57 or n == 55 or n == 52 then return "crash" end
	if n == 51 or n == 59 or n == 53 then return "ride" end
	if n == 41 or n == 43 or n == 45 or n == 47 or n == 48 or n == 50 then return "tom" end
	return nil
end

local function start_voice (n, vel)
	local kind = note_kind (n)
	if not kind then return end
	if kind == "chat" or kind == "ohat" then
		-- hats choke each other
		for i = #voices, 1, -1 do
			if voices[i].kind == "ohat" or voices[i].kind == "chat" then table.remove (voices, i) end
		end
	end
	local tomf = 90 + (n - 41) * 18
	voices[#voices + 1] = { kind = kind, t = 0, vel = vel / 127, ph = 0, hp = 0, tomf = tomf }
	if #voices > 24 then table.remove (voices, 1) end
end

function dsp_run (ins, outs, n_samples)
	local ctrl = CtrlPorts:array ()
	local kit = kits[math.floor (ctrl[1] + 0.5)] or kits[0]
	local tone = ctrl[2]
	local level = ctrl[3]
	local a = {}
	for s = 1, n_samples do a[s] = 0 end

	local two_pi = 6.283185307
	local inv = 1 / rate

	local function render (s0, s1)
		if s1 < s0 then return end
		for vi = #voices, 1, -1 do
			local v = voices[vi]
			local k = v.kind
			local t = v.t
			local ph = v.ph
			local hp = v.hp
			local g = v.vel
			local alive = true
			for s = s0, s1 do
				local sec = t * inv
				local x = 0
				if k == "kick" then
					local f = kit.kf1 + (kit.kf0 - kit.kf1) * math.exp (-sec * 28)
					ph = ph + f * inv
					local env = math.exp (-sec / kit.kd)
					x = math.sin (two_pi * ph) * env * 1.1
					if sec < 0.004 then x = x + (math.random () * 2 - 1) * 0.3 * (1 - sec / 0.004) end
					if env < 0.0005 then alive = false end
				elseif k == "snare" or k == "rim" or k == "clap" then
					local nd = kit.sd
					if k == "rim" then nd = 0.03 end
					local n = math.random () * 2 - 1
					hp = hp + 0.25 * (n - hp)
					local noise = (n - hp)
					local env = math.exp (-sec / nd)
					if k == "clap" then
						local burst = 1
						if sec < 0.03 then burst = (math.floor (sec * 100) % 2 == 0) and 1 or 0.3 end
						x = noise * env * burst * 0.8
					else
						ph = ph + kit.st * inv
						x = noise * env * 0.7 + math.sin (two_pi * ph) * math.exp (-sec / 0.05) * 0.5
					end
					if env < 0.0005 then alive = false end
				elseif k == "chat" or k == "ohat" or k == "crash" or k == "ride" then
					local d = kit.hd
					local amp = 0.35
					if k == "ohat" then d = 0.28 end
					if k == "crash" then d = 1.2; amp = 0.4 end
					if k == "ride" then d = 0.6; amp = 0.22 end
					local n = math.random () * 2 - 1
					hp = hp + 0.6 * (n - hp)
					local env = math.exp (-sec / d)
					x = (n - hp) * env * amp
					if env < 0.0005 then alive = false end
				elseif k == "tom" then
					local f = v.tomf * (1 + 0.6 * math.exp (-sec * 30))
					ph = ph + f * inv
					local env = math.exp (-sec / 0.32)
					x = math.sin (two_pi * ph) * env * 0.8
					if env < 0.0005 then alive = false end
				end
				a[s] = a[s] + x * g
				t = t + 1
			end
			v.t = t; v.ph = ph; v.hp = hp
			if not alive then table.remove (voices, vi) end
		end
	end

	local tme = 1
	for _, b in pairs (midiin) do
		local t = b["time"]
		render (tme, t - 1)
		tme = t
		local d = b["data"]
		if #d == 3 and (d[1] & 240) == 144 and d[3] > 0 then
			start_voice (d[2], d[3])
		elseif #d == 3 and (d[1] & 240) == 176 and (d[2] == 120 or d[2] == 123) then
			voices = {}
		end
	end
	render (tme, n_samples)

	-- kit colour: one-pole lowpass (Tone + kit brightness), optional sample-rate crush
	local coef = 0.08 + 0.9 * kit.bright * (0.4 + tone * 0.6)
	if coef > 1 then coef = 1 end
	local crush = kit.crush
	for s = 1, n_samples do
		lp_l = lp_l + coef * (a[s] - lp_l)
		local y = lp_l
		if crush > 1 then
			crush_count = crush_count + 1
			if crush_count >= crush then crush_count = 0; crush_hold = y end
			y = crush_hold
		end
		y = y * 0.5 * level
		if y > 1 then y = 1 elseif y < -1 then y = -1 end
		a[s] = y
	end

	for c = 1, #outs do
		outs[c]:set_table (a, n_samples)
	end
end
