"""Persistent transcription worker.

Keeps the Whisper model resident and answers one JSON line per WAV path
read from stdin.

Protocol:
  stdout: "READY" once the model is loaded
  stdin : absolute path of a 16 kHz mono 16-bit WAV, one per line
  stdout: {"ok": true, "text": "..."} or {"ok": false, "error": "..."}
"""

import json
import re
import sys
import wave
from itertools import groupby
from pathlib import Path

import numpy as np
from pywhispercpp.model import Model

DIRECTORY = Path(__file__).resolve().parent
sys.path.append(str(DIRECTORY))
from speech_activity import create_activity, prepare_audio, speech_only
from recognition_guard import normalized, recover
DEFAULT_ENTROPY_THRESHOLD = 2.4

# Redirected pipes default to the ANSI code page on Windows; force UTF-8 so the
# host always receives valid JSON and Chinese text.
for stream in (sys.stdin, sys.stdout, sys.stderr):
    try:
        stream.reconfigure(encoding="utf-8")
    except Exception:  # noqa: BLE001 - old Python or closed stream
        pass


def load(seconds):
    with wave.open(str(seconds), "rb") as audio:
        samples = np.frombuffer(audio.readframes(audio.getnframes()), dtype="<i2")
    return samples.astype(np.float32) / 32768.0


def join_short_regions(regions):
    # VAD includes 200 ms of padding on each side. Only bridge nearby fragments.
    spans = []
    for start, end in regions:
        if spans:
            left, right = spans[-1]
            if (start - right <= 1920 and min(right - left, end - start) <= 22400
                    and end - left <= 112000):
                spans[-1] = (left, max(right, end))
                continue
        spans.append((start, end))
    return spans


def restore_english(segments, whole):
    # Use two matching anchors to locate a short misheard term in a single segment.
    compact = "".join(c for c in whole if c.isalnum())
    original = "".join(s.text for s in segments)
    positions = [i for i, c in enumerate(original) if c.isalnum()]
    text = "".join(original[i] for i in positions)
    for token in re.finditer(r"[A-Za-z]{3,24}", compact):
        left, right = compact[max(0, token.start()-4):token.start()], compact[token.end():token.end()+4]
        if len(left) < 3 or len(right) < 3 or text.count(left) != 1 or text.count(right) != 1:
            continue
        a, b = text.index(left) + len(left), text.index(right)
        if not 2 <= b - a <= 6 or not re.fullmatch(r"[\u4e00-\u9fff]+", text[a:b]):
            continue
        if re.search("不|没|无|否|零|一|二|三|四|五|六|七|八|九|十", text[a:b]):
            continue
        start, end = positions[a], positions[b-1] + 1
        if original[start:end] != text[a:b]:
            continue
        for segment in segments:
            if 0 <= start and end <= len(segment.text):
                segment.text = segment.text[:start] + token.group() + segment.text[end:]
                return
            start -= len(segment.text)
            end -= len(segment.text)


class SenseVoice:
    def __init__(self, folder):
        from speaker_labels import load_runtime
        sherpa, _ = load_runtime(DIRECTORY / "speaker-runtime")
        self.engine = sherpa.OfflineRecognizer.from_sense_voice(
            model=str(folder / "model.int8.onnx"), tokens=str(folder / "tokens.txt"),
            language="zh", use_itn=True, num_threads=4)

    def decode(self, samples, regions, offset):
        from types import SimpleNamespace
        spans = []
        for a,b in regions or [(0,len(samples))]:
            if spans and a < spans[-1][1]:
                a = spans[-1][1] = (a + spans[-1][1]) // 2
            spans.append([a,b])
        segments = []
        for left,right in spans:
            for a in range(left,right,192000):
                b = min(a+192000,right)
                stream = self.engine.create_stream()
                stream.accept_waveform(16000,samples[a-offset*160:b-offset*160])
                self.engine.decode_stream(stream)
                text = re.sub(r'<\|.*?\|>', '', stream.result.text).strip()
                if any(c.isalnum() for c in text):
                    segments.append(SimpleNamespace(t0=a//160,t1=b//160,text=text))
        return segments,[s.text for s in segments]


def create_model():
    folder = DIRECTORY / "sensevoice"
    if all((folder / f).is_file() for f in ("model.int8.onnx","tokens.txt")):
        try:
            return SenseVoice(folder)
        except Exception as error:
            print(f"SenseVoice unavailable: {error}",file=sys.stderr,flush=True)
    model_path = DIRECTORY / "ggml-small-q5_1.bin"
    if not model_path.is_file():
        model_path = DIRECTORY / "ggml-large-v3-turbo-q5_0.bin"
    return Model(
        str(model_path),
        n_threads=max(2, min(8, (__import__("os").cpu_count() or 4) - 2)),
        context_params={"use_gpu": False},
        language="zh",
        suppress_nst=True,
        params_sampling_strategy=1,
        beam_search={"beam_size": 5, "patience": 1.0},
        temperature_inc=0.0,
        print_progress=False,
        print_realtime=False,
        print_timestamps=False,
    )


def find_repetition(segments):
    texts = ["".join(char for char in segment.text.casefold() if char.isalnum()) for segment in segments]
    first, score, index = len(texts), 0, 0
    for text, matching in groupby(texts):
        count = sum(1 for _ in matching)
        if len(text) >= 5 and count >= 3:
            first = min(first, index)
            score += count - 2
        index += count
    for index, text in enumerate(texts):
        for _, matching in groupby(text):
            length = sum(1 for _ in matching)
            if length >= 8:
                first = min(first, index)
                score += length - 7
    return first, score


def recognize(model, samples, threshold):
    return [
        segment for segment in model.transcribe(samples, entropy_thold=threshold, extract_probability=True)
        if segment.text.strip()
    ]


def transcribe_parts(model, samples, punctuator, restore, activity, *, final=False):
    duration = len(samples) / 16000
    samples, regions, offset = prepare_audio(activity, samples)
    if regions == []:
        return [], []
    if isinstance(model, SenseVoice):
        spans = join_short_regions(regions) if regions else regions
        segments, parts = model.decode(samples, spans, offset)
        if (len(segments) > 1 and duration >= 8 and re.search(r"[A-Za-z]{2,}", "".join(parts))
                and not find_repetition(segments)[1]):
            try:
                _, whole = model.decode(samples, None, 0)
                restore_english(segments, "".join(whole))
                parts = [segment.text for segment in segments]
            except Exception as error:
                print(f"Term review: {error}", file=sys.stderr, flush=True)
        return segments, parts
    segments = recognize(model, samples, DEFAULT_ENTROPY_THRESHOLD)
    first, score = find_repetition(segments)
    if score:
        # Restart at the loop so the decoder hears the remaining speech with fresh context.
        try:
            start = max(0, segments[first].t0)
            if len(samples) - start * 160 < 16000:
                start = 0
            threshold = DEFAULT_ENTROPY_THRESHOLD if start else 2.0
            retry = recognize(model, samples[start * 160:], threshold)
            candidate = (segments[:first] if start else []) + retry
            if retry and find_repetition(candidate)[1] < score:
                for segment in retry:
                    segment.t0 += start
                    segment.t1 += start
                segments = candidate
        except Exception as error:
            print(f"Whisper repetition retry: {error}", file=sys.stderr, flush=True)
    segments = speech_only(segments, regions, offset)
    parts = [segment.text.strip() for segment in segments]
    if punctuator is not None and parts:
        try:
            finish = final or duration - segments[-1].t1 / 100 >= 1
            parts = restore(parts, punctuator, finish)
        except Exception as error:
            print(f"Punctuation: {error}", file=sys.stderr, flush=True)
    return segments, parts


def main():
    model = create_model()
    activity = create_activity(DIRECTORY)
    punctuator = restore = None
    if not isinstance(model, SenseVoice):
        try:
            from transcript_punctuation import create_punctuator, restore_punctuation
            punctuator = create_punctuator(DIRECTORY)
            restore = restore_punctuation
        except Exception as error:
            print(f"Punctuation: {error}", file=sys.stderr, flush=True)
    once = len(sys.argv) == 4 and sys.argv[1] == "--once"
    def decode(audio):
        return transcribe_parts(model, audio, punctuator, restore, activity, final=once)

    if once:
        _, parts = recover(decode, load(Path(sys.argv[2])), DIRECTORY, activity=activity)
        Path(sys.argv[3]).write_text("\n".join(parts), encoding="utf-8")
        return

    speakers = None
    history = {}
    print("READY", flush=True)
    for line in sys.stdin:
        request = line.strip()
        if not request:
            continue
        try:
            data = json.loads(request) if request.startswith("{") else {"path": request}
            samples = load(Path(data["path"]))
            session = data.get("session")
            track = data.get("track")
            last_session, end, previous = history.get(track, (None, -1, ""))
            start = data.get("start", -1)
            if not session or session != last_session or start < 0 or abs(start - end) > 0.1:
                previous = ""
            segments, parts = recover(decode, samples, DIRECTORY, previous, activity)
            text = "\n".join(parts)
            history[track] = (session, data.get("end", -1), normalized(text)[-100:])
            result = {"ok": True, "text": text}
            if session and text:
                turns, labels = (), {}
                try:
                    from speaker_labels import Speakers, label_segment
                    if speakers is None:
                        speakers = Speakers(DIRECTORY / "speaker-models")
                    speakers.reset(session)
                    turns, labels = speakers.identify(samples)
                except Exception as error:
                    print(f"Speaker diarization: {error}", file=sys.stderr, flush=True)
                    result["speaker_warning"] = True
                result["lines"] = [
                    {"Seconds": segment.t0 / 100,
                     "EndSeconds": segment.t1 / 100,
                     "Speaker": label_segment(segment.t0 / 100, segment.t1 / 100, turns, labels)
                     if turns else "会议 · 未区分",
                     "Text": part}
                    for segment, part in zip(segments, parts)
                ]
            print(json.dumps(result, ensure_ascii=False), flush=True)
        except Exception as error:  # noqa: BLE001 - report every failure to the host
            print(json.dumps({"ok": False, "error": str(error)}, ensure_ascii=False), flush=True)


if __name__ == "__main__":
    main()
