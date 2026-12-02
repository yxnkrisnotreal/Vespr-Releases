"""Local Chatterbox Turbo inference using Resemble AI's pinned ONNX export."""
import io
import os
from pathlib import Path
import struct
import sys
import base64
import wave

ROOT = Path(__file__).resolve().parent
sys.path.extend(str(ROOT / name) for name in (
    "numpy", "onnxruntime", "tokenizers", "packaging", "flatbuffers", "protobuf"))

import numpy as np
import onnxruntime as ort
from tokenizers import Tokenizer


def session(name):
    options = ort.SessionOptions()
    options.intra_op_num_threads = min(4, os.cpu_count() or 1)
    options.log_severity_level = 3
    return ort.InferenceSession(str(ROOT / (name + "_q4.onnx")), options,
                                providers=["CPUExecutionProvider"])


def synthesize():
    profile = "american_voice.npz" if sys.argv[1] == "us" else "british_voice.npz"
    playback_rate = {"slow": 22080, "normal": 24000, "quick": 25920}[sys.argv[2]]
    with np.load(ROOT / profile, allow_pickle=False) as voice:
        condition, prompt, speaker, features = (voice[k] for k in ("condition", "prompt", "speaker", "features"))
    embed, lm, decoder = (session(name) for name in ("embed_tokens", "language_model", "conditional_decoder"))
    tokenizer = Tokenizer.from_file(str(ROOT / "tokenizer.json"))
    # Causal attention makes this prefix identical for every phrase in this voice.
    prefix_length = condition.shape[1]
    empty = {arg.name: np.zeros((1, 16, 0, 64), np.float16 if arg.type == "tensor(float16)" else np.float32)
             for arg in lm.get_inputs() if "past_key_values" in arg.name}
    _, *prefix_values = lm.run(None, dict(inputs_embeds=condition,
                                          attention_mask=np.ones((1, prefix_length), np.int64),
                                          position_ids=np.arange(prefix_length, dtype=np.int64)[None, :], **empty))
    prefix = dict(zip(empty, prefix_values))
    rng = np.random.default_rng()
    for line in sys.stdin.buffer:
        if line.strip() == b"end":
            sys.stdout.buffer.write(struct.pack("<I", 0))
            sys.stdout.buffer.flush()
            continue
        offset, encoded = line.split()
        part = base64.b64decode(encoded).decode("utf-8")
        ids = np.array([tokenizer.encode(part).ids], dtype=np.int64)
        embedding = embed.run(None, {"input_ids": ids})[0]
        length = prefix_length + embedding.shape[1]
        mask = np.ones((1, length), np.int64)
        positions = np.arange(prefix_length, length, dtype=np.int64)[None, :]
        cache = prefix
        tokens = [6561]
        for _ in range(1024):
            logits, *present = lm.run(None, dict(inputs_embeds=embedding, attention_mask=mask,
                                                 position_ids=positions, **cache))
            scores = logits[0, -1]
            used = np.unique(tokens)
            scores[used] = np.where(scores[used] < 0, scores[used] * 1.2, scores[used] / 1.2)
            # Sample among close acoustic alternatives for less rigid emphasis.
            candidates = np.argpartition(scores, -5)[-5:]
            weights = np.exp((scores[candidates] - scores[candidates].max()) / 0.65)
            token = int(rng.choice(candidates, p=weights / weights.sum()))
            if token == 6562:
                break
            tokens.append(token)
            embedding = embed.run(None, {"input_ids": np.array([[token]], np.int64)})[0]
            mask = np.pad(mask, ((0, 0), (0, 1)), constant_values=1)
            positions = positions[:, -1:] + 1
            cache = dict(zip(cache, present))
        else:
            raise ValueError("Voice generation exceeded the phrase length limit")
        if len(tokens) == 1:
            continue
        speech = np.concatenate((prompt, np.array([tokens[1:] + [4299] * 3], np.int64)), axis=1)
        audio = decoder.run(None, dict(speech_tokens=speech, speaker_embeddings=speaker,
                                       speaker_features=features))[0]
        if not np.isfinite(audio).all():
            raise ValueError("Invalid speech output")
        audio = audio.reshape(-1)
        onset = np.flatnonzero(np.abs(audio) > 0.003)
        if onset.size:
            audio = audio[max(0, onset[0] - 360):]
        buffer = io.BytesIO()
        with wave.open(buffer, "wb") as wav:
            wav.setparams((1, 2, playback_rate, 0, "NONE", "not compressed"))
            wav.writeframes((np.clip(audio, -1, 1) * 32767).astype("<i2").tobytes())
        data = buffer.getvalue()
        sys.stdout.buffer.write(struct.pack("<II", len(data), int(offset)) + data)
        sys.stdout.buffer.flush()


if __name__ == "__main__":
    synthesize()
