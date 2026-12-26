"""《半边晴》原创双段配乐。离线渲染，依赖 numpy、scipy、lameenc。"""
from pathlib import Path
import numpy as np
from scipy.signal import fftconvolve
import lameenc

out = Path(__file__).resolve().parents[1] / 'public/audio/epilogue'
out.mkdir(exist_ok=True)
rate = 44100
rng = np.random.default_rng(403)
bar = 3.6
# 6/8，前段的上行问句在雨停后高八度重现
opening = [
    (38, 57, 62, 66, 69), (33, 57, 61, 64, 69), (35, 54, 59, 62, 66), (30, 54, 57, 61, 66),
    (31, 55, 59, 62, 69), (38, 54, 57, 62, 66), (40, 55, 59, 62, 66), (33, 52, 57, 62, 64)]
melody = [
    [(0,66),(3,69),(4,71)], [(0,69),(2,64)], [(0,62),(2,64),(3,66)], [(1,61)],
    [(0,59),(2,62),(3,69),(5,66)], [(0,64),(2,62)], [(0,59),(3,64),(4,66)], [(0,64)]]
answer = [
    [(0,78),(1,76),(2,74),(3,81),(5,78)], [(0,76),(3,73),(4,69)],
    [(0,71),(2,73),(3,74),(4,78)], [(0,76),(2,74),(3,73)],
    [(0,71),(1,74),(2,78),(3,81),(5,83)], [(0,81),(2,78),(3,76),(4,74)],
    [(0,71),(2,69),(3,76),(4,78)], [(0,74),(3,73)],
    [(0,69),(2,71),(3,74)], [(1,66),(3,64)], [(0,62),(2,64),(3,66)], [(0,62)]]


def voice(midi, bow=False):
    t = np.arange(int(rate * (4.4 if bow else 5.2))) / rate
    f = 440 * 2 ** ((midi - 69) / 12)
    phase = t * f * 2 * np.pi
    y = np.zeros_like(t)
    if bow:
        for cents in (-7, -3, 2, 6):
            p = phase * 2 ** (cents/1200) + .24*np.sin(t*rng.uniform(28,34)) + rng.uniform(0,6)
            for k in range(1, 10):
                y += np.sin(k*p) / (4*k**1.38)
        return y * np.minimum(1,t/.9) * np.clip((4.4-t)/1.65,0,1)
    for k, strength in enumerate([1,.38,.2,.115,.072,.036,.018,.01],1):
        ph = k * phase * np.sqrt(1+.00013*k*k)
        y += strength * (np.sin(ph) + .53*np.sin(1.00093*ph)) * np.exp(-t*(.51+.132*k)*f**.22/2.65)
    return y * (1-np.exp(-t*235)) * np.clip((5.2-t)*3,0,1)


def render(name, chords, tune, swell):
    mix = np.zeros((int(rate*(bar*len(chords)+5)),2))
    def note(at, key, level, bow=False):
        val = voice(key,bow)*level
        start = int(rate*at)
        pan = np.clip((key-58)/80,-.3,.3)
        mix[start:start+len(val)] += val[:,None]*np.array([.7-pan,.7+pan])
    for i, chord in enumerate(chords):
        at = .28 + i*bar
        note(at, chord[0], .29)
        for j,idx in enumerate([1,2,3,4,3]):
            if not swell and j in (2,4): continue
            note(at+(j+1)*.6+rng.uniform(-.027,.026),chord[idx],.13+.055*(j==2))
        for beat,midi in tune[i]:
            note(at+beat*.6+.028,midi,.47 if swell else .37)
        if swell or i>=4:
            amp = (.22 if i<8 else .10) if swell else .09
            for midi in [chord[0]+12,chord[2],chord[3]]:
                note(at,midi,amp,True)
    t=np.arange(rate*3)/rate
    for c in range(2):
        impulse=rng.normal(size=len(t))*np.exp(-2.7*t)
        impulse[:1200]=0
        mix[:,c]+=fftconvolve(mix[:,c],impulse/np.linalg.norm(impulse))[:len(mix)]*.26
    mix[-rate*4:]*=np.linspace(1,0,rate*4)[:,None]
    enc=lameenc.Encoder()
    enc.set_in_sample_rate(rate)
    enc.set_channels(2)
    enc.set_bit_rate(192)
    enc.set_quality(2)
    raw=(np.tanh(mix*.77)*27500).astype('<i2').tobytes()
    (out/(name+'.mp3')).write_bytes(enc.encode(raw)+enc.flush())


render('question',opening,melody,False)
render('answer',opening[4:]+opening[:4]+opening[4:7]+[opening[0]],answer,True)
render('afterglow',opening[:4]+opening[4:7]+[opening[0]],melody[:7]+[[(0,62)]],False)
