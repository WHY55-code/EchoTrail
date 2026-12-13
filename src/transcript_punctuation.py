"""Restore punctuation without rewriting words or moving their timestamps."""
import re

from speaker_labels import load_runtime


MARKS = "，。！？、；：,.!?;:"
TEXT_CHARACTER = re.compile(r"[^\s" + re.escape(MARKS) + "]")


def create_punctuator(directory):
    model = directory / "punctuation-models" / "model.int8.onnx"
    if not model.is_file():
        return None
    sherpa, _ = load_runtime(directory / "speaker-runtime")
    return sherpa.OfflinePunctuation(
        sherpa.OfflinePunctuationConfig(
            model=sherpa.OfflinePunctuationModelConfig(
                ct_transformer=str(model), provider="cpu", num_threads=1
            )
        )
    )


def restore_punctuation(parts, punctuator, finish):
    source = "\n".join(parts)
    original = list(TEXT_CHARACTER.finditer(source))
    if not original:
        return parts
    predicted = punctuator.add_punctuation(source.replace("\n", " "))
    restored = list(TEXT_CHARACTER.finditer(predicted))
    if [match.group().casefold() for match in original] != [
        match.group().casefold() for match in restored
    ]:
        return parts

    edits = []
    for index, (before, after) in enumerate(zip(original, restored)):
        end = index + 1 == len(original)
        if end and not finish:
            break
        source_end = len(source) if end else original[index + 1].start()
        predicted_end = len(predicted) if end else restored[index + 1].start()
        gap = source[before.end():source_end]
        if any(char in MARKS for char in gap):
            continue
        if not end and not gap and before.group().isascii() and original[index + 1].group().isascii():
            if before.group().isalnum() and original[index + 1].group().isalnum():
                continue
        added = "".join(char for char in predicted[after.end():predicted_end] if char in MARKS)
        if added:
            edits.append((before.end(), added))

    for offset, added in reversed(edits):
        source = source[:offset] + added + source[offset:]
    return source.split("\n")
