"""Local, in-meeting speaker labels. Voice embeddings live only in this worker."""
from pathlib import Path
from functools import lru_cache
import os
import sys

import numpy as np

RATE = 16000
MIN_MATCH_SECONDS = 1.0
SIMILARITY = 0.64


@lru_cache(maxsize=1)
def load_runtime(runtime):
    sys.path.insert(0, str(runtime))
    dll_search = os.add_dll_directory(str(runtime / "Scripts"))
    import sherpa_onnx

    return sherpa_onnx, dll_search


class Speakers:
    def __init__(self, directory: Path):
        sherpa, _ = load_runtime(directory.parent / "speaker-runtime")

        model_path = directory / "embedding.onnx"
        embedding = sherpa.SpeakerEmbeddingExtractorConfig(
            model=str(model_path), num_threads=2, provider="cpu"
        )
        self.embeddings = sherpa.SpeakerEmbeddingExtractor(embedding)
        self.diarizer = sherpa.OfflineSpeakerDiarization(
            sherpa.OfflineSpeakerDiarizationConfig(
                segmentation=sherpa.OfflineSpeakerSegmentationModelConfig(
                    pyannote=sherpa.OfflineSpeakerSegmentationPyannoteModelConfig(
                        model=str(directory / "segmentation.onnx")
                    ),
                    num_threads=2,
                    provider="cpu",
                ),
                embedding=embedding,
                clustering=sherpa.FastClusteringConfig(num_clusters=-1, threshold=0.65),
                min_duration_on=0.35,
                min_duration_off=0.25,
            )
        )
        self.session = None
        self.centers = []

    def reset(self, session):
        if session != self.session:
            self.session = session
            self.centers.clear()

    def embedding(self, audio):
        stream = self.embeddings.create_stream()
        stream.accept_waveform(RATE, audio)
        stream.input_finished()
        if not self.embeddings.is_ready(stream):
            return None
        vector = np.asarray(self.embeddings.compute(stream), dtype=np.float32)
        norm = np.linalg.norm(vector)
        return vector / norm if np.isfinite(norm) and norm > 0 else None

    def identify(self, audio):
        turns = self.diarizer.process(audio).sort_by_start_time()
        speaker_ids = {turn.speaker for turn in turns}
        profiles = {}
        for speaker in sorted(speaker_ids):
            candidates = sorted(
                (turn for turn in turns if turn.speaker == speaker),
                key=lambda turn: turn.end - turn.start,
                reverse=True,
            )
            for turn in candidates:
                if turn.end - turn.start < MIN_MATCH_SECONDS:
                    break
                if any(
                    other.speaker != speaker
                    and min(turn.end, other.end) - max(turn.start, other.start) > 0.2
                    for other in turns
                ):
                    continue
                start, end = max(0, int(turn.start * RATE)), int(turn.end * RATE)
                vector = self.embedding(audio[start:end])
                if vector is not None:
                    profiles[speaker] = vector
                    break

        known = len(self.centers)
        matches = sorted(
            ((float(np.dot(vector, center)), speaker, label)
             for speaker, vector in profiles.items()
             for label, center in enumerate(self.centers[:known])),
            reverse=True,
        )
        labels = {}
        used_labels = set()
        for score, speaker, label in matches:
            if score < SIMILARITY:
                break
            if speaker in labels or label in used_labels:
                continue
            labels[speaker] = label
            used_labels.add(label)
            update = 0.8 * self.centers[label] + 0.2 * profiles[speaker]
            self.centers[label] = update / np.linalg.norm(update)
        for speaker, vector in profiles.items():
            if speaker not in labels:
                labels[speaker] = len(self.centers)
                self.centers.append(vector)
        return turns, labels


def label_segment(start, end, turns, labels):
    overlaps = {}
    for turn in turns:
        duration = min(end, turn.end) - max(start, turn.start)
        if duration > 0:
            overlaps[turn.speaker] = overlaps.get(turn.speaker, 0.0) + duration
    ranked = sorted(overlaps, key=overlaps.get, reverse=True)
    if not ranked:
        return "会议 · 未区分"
    best = ranked[0]
    if len(ranked) > 1 and overlaps[ranked[1]] >= max(0.3, overlaps[best] * 0.45):
        return "会议 · 多人发言"
    return f"发言人 {labels[best] + 1}" if best in labels else "会议 · 未区分"
