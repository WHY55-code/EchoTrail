"""Temporary captions only. The normal worker receives the original audio."""
import base64
import json
from pathlib import Path
import sys
import numpy as np

root = Path.cwd()
sys.path.insert(0, str(root))
from speaker_labels import load_runtime

runtime, _ = load_runtime(root / "speaker-runtime")
folder = root / "paraformer-stream"
engine = runtime.OnlineRecognizer.from_paraformer(
    encoder=str(folder / "encoder.int8.onnx"),
    decoder=str(folder / "decoder.int8.onnx"),
    tokens=str(folder / "tokens.txt"), num_threads=2)
key = None
print("READY", flush=True)
for line in sys.stdin:
    segment, tracks = json.loads(line)
    if segment != key:
        key = segment
        streams = [engine.create_stream() for _ in tracks]
    texts = []
    for stream, chunk in zip(streams, tracks):
        if chunk:
            pcm = np.frombuffer(base64.b64decode(chunk), dtype="<i2")
            samples = pcm.astype(np.float32) / 32768
            for start in range(0, len(samples), 1600):
                stream.accept_waveform(16000, samples[start:start+1600])
                while engine.is_ready(stream):
                    engine.decode_stream(stream)
        texts.append(engine.get_result(stream).strip())
    print(json.dumps(texts), flush=True)
