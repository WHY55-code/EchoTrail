"""Persistent transcription worker.

Keeps the Whisper model resident and answers one JSON line per WAV path
read from stdin.

Protocol:
  stdout: "READY" once the model is loaded
  stdin : absolute path of a 16 kHz mono 16-bit WAV, one per line
  stdout: {"ok": true, "text": "..."} or {"ok": false, "error": "..."}
"""

import json
import sys
import wave
from itertools import groupby
from pathlib import Path

import numpy as np
from pywhispercpp.model import Model

DIRECTORY = Path(__file__).resolve().parent
sys.path.append(str(DIRECTORY))
from speech_activity import create_activity, prepare_audio, speech_only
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


def create_model():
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
    try:
        from transcript_punctuation import create_punctuator, restore_punctuation
        punctuator = create_punctuator(DIRECTORY)
        restore = restore_punctuation
    except Exception as error:
        print(f"Punctuation: {error}", file=sys.stderr, flush=True)
    if len(sys.argv) == 4 and sys.argv[1] == "--once":
        _, parts = transcribe_parts(model, load(Path(sys.argv[2])), punctuator, restore, activity, final=True)
        Path(sys.argv[3]).write_text("\n".join(parts), encoding="utf-8")
        return

    speakers = None
    print("READY", flush=True)
    for line in sys.stdin:
        request = line.strip()
        if not request:
            continue
        try:
            data = json.loads(request) if request.startswith("{") else {"path": request}
            samples = load(Path(data["path"]))
            segments, parts = transcribe_parts(model, samples, punctuator, restore, activity)
            text = "\n".join(parts)
            result = {"ok": True, "text": text}
            session = data.get("session")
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
