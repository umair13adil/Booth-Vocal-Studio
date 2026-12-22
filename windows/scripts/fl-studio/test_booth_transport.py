"""Runs the FL Studio script against a stand-in for FL's modules: python3 windows/scripts/fl-studio/test_booth_transport.py

The byte strings are the ones FlLiveTests.cs checks, so the script and Booth can't drift apart."""

import os
import sys
import types
import unittest

calls = []
fl = types.SimpleNamespace(playing=False, mode=0, pos=0, length=80000, title="Love.flp - FL Studio 2024", assigned=True, sent=[])


def _module(name, **functions):
    m = types.ModuleType(name)
    for k, v in functions.items():
        setattr(m, k, v)
    sys.modules[name] = m


def _set_pos(value, mode):
    calls.append("pos in song" if fl.mode == 1 else "pos in pattern")
    fl.pos = value


def _toggle_play():
    fl.playing = not fl.playing


_module("transport", isPlaying=lambda: fl.playing, getLoopMode=lambda: fl.mode, start=_toggle_play,
        setLoopMode=lambda: setattr(fl, "mode", 1 - fl.mode), stop=lambda: setattr(fl, "playing", False),
        setSongPos=_set_pos, getSongPos=lambda mode: fl.pos, getSongLength=lambda mode: fl.length)
_module("device", isAssigned=lambda: fl.assigned, midiOutSysex=fl.sent.append)
_module("ui", getProgTitle=lambda: fl.title)

sys.path.insert(0, os.path.join(os.path.dirname(os.path.abspath(__file__)), "BoothTransport"))
import device_BoothTransport as script  # noqa: E402


def send(hex_bytes):
    event = types.SimpleNamespace(sysex=bytes.fromhex(hex_bytes), handled=False)
    script.OnSysEx(event)
    return event.handled


class BoothTransportTests(unittest.TestCase):
    def setUp(self):
        fl.playing, fl.mode, fl.pos, fl.assigned = False, 0, 0, True
        fl.sent.clear()
        calls.clear()

    def test_play_switches_to_song_mode_before_moving(self):
        self.assertTrue(send("F0 7D 42 54 01 05 00 00 61 54 F7"))  # play from 12.5 s
        self.assertEqual((fl.playing, fl.mode, fl.pos), (True, 1, 12500))
        self.assertEqual(calls, ["pos in song"])

    def test_play_while_playing_does_not_pause(self):
        fl.playing, fl.mode = True, 1
        send("F0 7D 42 54 01 05 00 00 61 54 F7")
        self.assertTrue(fl.playing)

    def test_status_bytes(self):
        fl.playing, fl.mode, fl.pos, fl.title = True, 1, 12500, "Lé"
        send("F0 7D 42 54 04 05 F7")
        self.assertEqual(fl.sent[-1], bytes.fromhex("F0 7D 42 54 41 05 03 00 00 61 54 00 04 71 00 04 0C 0C 03 0A 09 F7"))
        self.assertTrue(all(b < 0x80 for b in fl.sent[-1][1:-1]))

    def test_stop(self):
        fl.playing = True
        send("F0 7D 42 54 02 06 F7")
        self.assertFalse(fl.playing)

    def test_leaves_other_devices_messages_alone(self):
        self.assertFalse(send("F0 7E 7F 06 01 F7"))
        self.assertEqual(fl.sent, [])

    def test_no_output_port_does_not_crash(self):
        fl.assigned = False
        send("F0 7D 42 54 04 05 F7")
        self.assertEqual(fl.sent, [])


if __name__ == "__main__":
    unittest.main()
