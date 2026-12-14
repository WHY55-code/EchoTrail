"""Local speech detection for Whisper, using the bundled speaker runtime."""
import sys

import numpy as np

from speaker_labels import RATE, load_runtime

# Very low digital noise is sometimes classified as speech. Require two
# 20 ms frames above -68 dBFS within a detected speech region.
ENERGY_FRAME = RATE // 50
MIN_RMS = 0.0004
MIN_TEXT_CONFIDENCE = 0.32
PADDING = RATE // 5
SAMPLES_PER_TICK = RATE // 100


class SpeechActivity:
    def __init__(self, directory):
        sherpa, _ = load_runtime(directory / "speaker-runtime")
        model = sherpa.SileroVadModelConfig(
            model=str(directory / "silero_vad.onnx"),
            threshold=0.45,
            min_speech_duration=0.10,
            min_silence_duration=0.25,
        )
        config = sherpa.VadModelConfig(
            silero_vad=model, sample_rate=RATE, num_threads=1, provider="cpu"
        )
        self.detector = sherpa.VoiceActivityDetector(config, buffer_size_in_seconds=60)
        self.window = model.window_size

    def prepare(self, samples):
        self.detector.reset()
        tail = (-len(samples)) % self.window
        padded = np.pad(samples, (0, tail)) if tail else samples
        for start in range(0, len(padded), self.window):
            self.detector.accept_waveform(padded[start:start + self.window])
        self.detector.flush()

        regions = []
        while not self.detector.empty():
            speech = self.detector.front
            start = max(0, speech.start)
            end = min(len(samples), speech.start + len(speech.samples))
            self.detector.pop()
            usable = (end - start) // ENERGY_FRAME * ENERGY_FRAME
            if usable >= 2 * ENERGY_FRAME:
                frames = samples[start:start + usable].reshape(-1, ENERGY_FRAME)
                if np.count_nonzero(np.mean(frames * frames, axis=1) >= MIN_RMS ** 2) >= 2:
                    regions.append((max(0, start - PADDING), min(len(samples), end + PADDING)))

        # Keep the original timeline and leave the input intact for speaker labeling.
        filtered = np.zeros_like(samples)
        for start, end in regions:
            filtered[start:end] = samples[start:end]
        return filtered, regions


def create_activity(directory):
    try:
        if not (directory / "silero_vad.onnx").is_file():
            raise FileNotFoundError("silero_vad.onnx")
        return SpeechActivity(directory)
    except Exception as error:
        print(f"Speech activity detection unavailable: {error}", file=sys.stderr, flush=True)
        return None


def prepare_audio(activity, samples):
    if activity is not None:
        try:
            filtered, regions = activity.prepare(samples)
            if not regions:
                return filtered, regions, 0
            start = regions[0][0] // SAMPLES_PER_TICK * SAMPLES_PER_TICK
            end = regions[-1][1]
            return filtered[start:end], regions, start // SAMPLES_PER_TICK
        except Exception as error:
            print(f"Speech activity detection: {error}", file=sys.stderr, flush=True)
    return samples, None, 0


def speech_only(segments, regions, offset):
    if regions is None:
        return segments
    # Map the clipped input back to the original timing used by playback.
    accepted = []
    for segment in segments:
        # Leave short replies to the speech detector. Longer, very uncertain
        # decodes can be hallucinations even when the input resembles speech.
        if segment.probability < MIN_TEXT_CONFIDENCE and sum(c.isalnum() for c in segment.text) >= 5:
            continue
        segment.t0 += offset
        segment.t1 += offset
        if any(
            segment.t0 * SAMPLES_PER_TICK < end and segment.t1 * SAMPLES_PER_TICK > start
            for start, end in regions
        ):
            accepted.append(segment)
    return accepted
