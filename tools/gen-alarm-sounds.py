# Synthesises OnCue's alarm sounds (original, generated here; no third-party audio).
# Usage: python tools/gen-alarm-sounds.py src/OnCue.Web.Client/wwwroot/sounds
import math, struct, wave, sys, os
SR = 16000
DUR = 24.0  # seconds; iOS notification sounds must be <= 30 s
out = sys.argv[1]
os.makedirs(out, exist_ok=True)

def tone(buf, start, freq, length, amp, partials=((1,1.0),), decay=4.0, attack=0.004):
    n0 = int(start*SR); n = int(length*SR)
    for i in range(n):
        k = n0+i
        if k >= len(buf): break
        t = i/SR
        env = min(1.0, t/attack) * math.exp(-decay*t)
        s = 0.0
        for mult, a in partials:
            s += a*math.sin(2*math.pi*freq*mult*t)
        buf[k] += amp*env*s

def write(name, buf):
    peak = max(abs(x) for x in buf) or 1
    g = 0.89/peak
    fade = int(0.02*SR)
    with wave.open(os.path.join(out, f"alarm_{name}.wav"), "wb") as w:
        w.setnchannels(1); w.setsampwidth(2); w.setframerate(SR)
        frames = bytearray()
        for i, x in enumerate(buf):
            f = 1.0
            if i < fade: f = i/fade
            if i > len(buf)-fade: f = (len(buf)-i)/fade
            frames += struct.pack('<h', int(max(-1,min(1,x*g*f))*32767))
        w.writeframes(bytes(frames))

N = int(DUR*SR)
bell = ((1,1.0),(2.0,0.35),(3.01,0.18),(4.2,0.08))
marimba = ((1,1.0),(3.93,0.25),(9.2,0.05))

# Sunrise: a rising major arpeggio that gets busier, like light coming up.
b = [0.0]*N
notes = [523.25, 659.25, 783.99, 1046.5]
t, step = 0.0, 0.55
while t < DUR - 1:
    for j, f in enumerate(notes):
        tone(b, t + j*step*0.5, f, 1.6, 0.5, bell, decay=3.0)
    t += step*2.4
    step = max(0.22, step*0.93)
write("sunrise", b)

# Classic: four short digital beeps, pause, repeat.
b = [0.0]*N
t = 0.0
while t < DUR - 0.6:
    for j in range(4):
        tone(b, t + j*0.13, 1760, 0.08, 0.6, ((1,1.0),(3,0.2)), decay=0.0, attack=0.002)
    t += 1.0
write("classic", b)

# Pulse: a steady two-note pulse with a soft attack.
b = [0.0]*N
t, i = 0.0, 0
while t < DUR - 0.5:
    tone(b, t, 440 if i % 2 == 0 else 554.37, 0.42, 0.6, ((1,1.0),(2,0.3)), decay=5.0, attack=0.03)
    t += 0.5; i += 1
write("pulse", b)

# Bright: a pentatonic marimba tune.
b = [0.0]*N
tune = [784, 880, 1047, 880, 784, 659, 784, 1047, 1175, 1047, 880, 784]
t, i = 0.0, 0
while t < DUR - 0.5:
    tone(b, t, tune[i % len(tune)], 0.9, 0.55, marimba, decay=6.0)
    t += 0.19 if i % 12 != 11 else 0.6
    i += 1
write("bright", b)
print("ok")
