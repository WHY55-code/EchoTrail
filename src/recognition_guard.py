"""Bounded recovery for anomalous 12-second ASR windows."""
import re
from types import SimpleNamespace

import numpy as np

from speaker_labels import load_runtime

FAILED = "〔识别失败〕"
# Longer units repeated three times exceed the 240-character window limit.
LOOP = re.compile(r"(.)\1{7,}|(.{2,4})\2{5,}|(.{5,80})\3{2,}")


def normalized(text):
    return "".join(c for c in text.casefold() if c.isalnum())


def suspect(parts, seconds, previous=""):
    text = normalized("".join(parts))
    if not text:
        return True
    if len(text) > max(48, seconds * 20) or LOOP.search(text):
        return True
    return any(previous.endswith(text[:n]) for n in range(18, min(len(text), len(previous)) + 1))


def auxiliary(samples, directory):
    folder = directory / "paraformer-stream"
    paths = [folder / name for name in ("encoder.int8.onnx", "decoder.int8.onnx", "tokens.txt")]
    if not all(path.is_file() for path in paths):
        return ""
    sherpa, _ = load_runtime(directory / "speaker-runtime")
    engine = sherpa.OnlineRecognizer.from_paraformer(
        encoder=str(paths[0]), decoder=str(paths[1]), tokens=str(paths[2]), num_threads=2
    )
    stream = engine.create_stream()
    for start in range(0, len(samples), 1600):
        stream.accept_waveform(16000, samples[start:start + 1600])
        while engine.is_ready(stream):
            engine.decode_stream(stream)
    stream.accept_waveform(16000, np.zeros(25600, dtype=np.float32))
    stream.input_finished()
    while engine.is_ready(stream):
        engine.decode_stream(stream)
    return engine.get_result(stream).strip()


def fallback(audio, directory, previous, offset):
    try:
        text = auxiliary(audio, directory)
    except Exception:
        text = ""
    if suspect([text], len(audio) / 16000, previous):
        text = FAILED
    segment = SimpleNamespace(t0=offset, t1=offset + len(audio) // 160, text=text)
    return [segment], [text]


def recover(decode, samples, directory, previous="", activity=None):
    segments, parts = decode(samples)
    seconds = len(samples) / 16000
    if not parts or not suspect(parts, seconds, previous):
        return segments, parts

    # Change the cut points, then restore absolute times for speaker matching.
    split = (len(samples) // 320) * 160
    if split < 8000:
        return fallback(samples, directory, previous, 0)

    # Use the unsplit VAD timeline: a word near the cut can vanish in one half.
    regions = [(s.t0 * 160, s.t1 * 160) for s in segments]
    if activity is not None:
        try:
            _, detected = activity.prepare(samples)
            if detected:
                regions = detected
        except Exception:
            pass
    retry, words = [], []
    for start, audio in ((0, samples[:split]), (split, samples[split:])):
        offset = start // 160
        context = previous if not start else normalized("".join(words))[-100:]
        try:
            chunks, texts = decode(audio)
        except Exception:
            chunks, texts = [], []
        for chunk in chunks:
            chunk.t0 += offset
            chunk.t1 += offset
        spans = [(max(a, start), min(b, start + len(audio))) for a, b in regions
                 if b > start and a < start + len(audio)]
        if not spans and not texts:
            continue
        missing = any(not any(c.t1 * 160 > a and c.t0 * 160 < b for c in chunks)
                      for a, b in spans)
        if missing or suspect(texts, len(audio) / 16000, context):
            chunks, texts = fallback(audio, directory, context, offset)
        retry.extend(chunks)
        words.extend(texts)
    if FAILED not in words and suspect(words, seconds, previous):
        return fallback(samples, directory, previous, 0)
    return retry, words
