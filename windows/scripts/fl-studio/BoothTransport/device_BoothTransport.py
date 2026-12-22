# name=Booth Transport
# url=https://github.com/umair13adil/booth
"""Lets Booth play the song that is open in FL Studio, in Song mode.

Install: see "Play live from an open FL Studio" in windows/README.md.

Booth sends a SysEx request on the "Booth" MIDI port and this script answers every one with a status on the
"Booth Reply" port, so Booth knows which project is open and where FL Studio really is. It never edits the project.
The same layout lives in src/Booth.Core/FLStudio/FlLiveProtocol.cs.

  request  F0 7D 42 54 <command> <seq> [<position ms, 4 x 7 bits, high first>] F7
           command: 1 play from position, 2 stop, 3 go to position, 4 status only
  status   F0 7D 42 54 41 <seq> <flags> <position ms, 4 x 7 bits> <length ms, 4 x 7 bits> <title, UTF-8 as nibbles> F7
           flags: 1 playing, 2 Song mode
"""

import device
import transport
import ui

HEADER = bytes([0xF0, 0x7D, 0x42, 0x54])
PLAY, STOP, SEEK, STATUS = 1, 2, 3, 4
REPLY = 0x41
MS = 0  # midi.SONGLENGTH_MS
SONG_MODE = 1
MAX_TITLE = 200


def _pack(value):
    value = max(0, min(int(value), (1 << 28) - 1))
    return [(value >> 21) & 0x7F, (value >> 14) & 0x7F, (value >> 7) & 0x7F, value & 0x7F]


def _unpack(data):
    return (data[0] << 21) | (data[1] << 14) | (data[2] << 7) | data[3]


def _song_mode():
    # setLoopMode() is a toggle between Pattern and Song.
    if transport.getLoopMode() != SONG_MODE:
        transport.setLoopMode()


def _reply(seq):
    if not device.isAssigned():
        print('Booth Transport: no output port. Give "Booth Reply" the same port number as the "Booth" input.')
        return
    flags = (1 if transport.isPlaying() else 0) | (2 if transport.getLoopMode() == SONG_MODE else 0)
    title = []
    for b in ui.getProgTitle().encode("utf-8")[:MAX_TITLE]:
        title += [b >> 4, b & 0x0F]
    body = [REPLY, seq, flags] + _pack(transport.getSongPos(MS)) + _pack(transport.getSongLength(MS)) + title
    device.midiOutSysex(HEADER + bytes(body) + b"\xF7")


def OnInit():
    print("Booth Transport ready")


def OnSysEx(event):
    data = bytes(event.sysex or b"")
    if len(data) < 7 or data[:4] != HEADER or data[-1] != 0xF7:
        return
    event.handled = True
    command, seq, args = data[4], data[5], data[6:-1]
    if command in (PLAY, SEEK) and len(args) != 4:
        return

    if command == PLAY:
        # Song mode first: a position set in Pattern mode would move inside the pattern instead.
        _song_mode()
        transport.setSongPos(_unpack(args), MS)
        if not transport.isPlaying():  # start() is play/pause
            transport.start()
    elif command == SEEK:
        _song_mode()
        transport.setSongPos(_unpack(args), MS)
    elif command == STOP:
        transport.stop()
    elif command != STATUS:
        return
    _reply(seq)
