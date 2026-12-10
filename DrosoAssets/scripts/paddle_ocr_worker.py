#!/usr/bin/env python3
"""Local, page-based text detection and recognition for Droso."""
import base64
import io
import json
import os
import sys
from pathlib import Path

os.environ.setdefault("PADDLE_PDX_DISABLE_MODEL_SOURCE_CHECK", "True")
os.environ.setdefault("OMP_NUM_THREADS", "4")
os.environ.setdefault("MKL_NUM_THREADS", "4")
protocol = sys.stdout
sys.stdout = sys.stderr


def send(value):
    protocol.write(json.dumps(value, ensure_ascii=False, separators=(",", ":")) + "\n")
    protocol.flush()


def main():
    from paddleocr import DocImgOrientationClassification, PaddleOCR
    import numpy as np
    from PIL import Image

    cache = Path(os.environ.get("PADDLE_PDX_CACHE_HOME", str(Path.home() / ".paddlex"))) / "official_models"
    orientation_name = "PP-LCNet_x1_0_doc_ori"
    orientation_path = cache / orientation_name
    preparing = "--prepare" in sys.argv
    orientation = None
    if preparing or orientation_path.is_dir():
        orientation = DocImgOrientationClassification(
            model_name=orientation_name,
            model_dir=None if preparing else str(orientation_path),
            device="cpu",
            enable_mkldnn=False,
            cpu_threads=2,
        )

    def create_engine(script):
        recognizer_name = {"latin": "latin_PP-OCRv5_mobile_rec", "arabic": "arabic_PP-OCRv5_mobile_rec"}[script]
        options = {}
        if not preparing:
            detector = cache / "PP-OCRv5_mobile_det"
            recognizer = cache / recognizer_name
            if not detector.is_dir() or not recognizer.is_dir():
                raise FileNotFoundError("Modelli PaddleOCR non disponibili: eseguire setup-paddle.ps1.")
            options = {"text_detection_model_dir": str(detector), "text_recognition_model_dir": str(recognizer)}
        return PaddleOCR(
            text_detection_model_name="PP-OCRv5_mobile_det",
            text_recognition_model_name=recognizer_name,
            use_doc_orientation_classify=False,
            use_doc_unwarping=False,
            use_textline_orientation=False,
            text_det_limit_side_len=2560,
            text_det_limit_type="max",
            text_rec_score_thresh=0.0,
            device="cpu",
            enable_mkldnn=False,
            **options,
        )
    engines = {"latin": create_engine("latin")}
    if preparing:
        create_engine("arabic")
        send({"ready": True})
        return
    send({"ready": True, "orientation": orientation is not None})
    for line in sys.stdin:
        request = None
        try:
            request = json.loads(line)
            script = request.get("script", "latin")
            if script not in ("latin", "arabic", "orientation"):
                raise ValueError("Scrittura OCR non supportata")
            image_bytes = base64.b64decode(request["image"], validate=True)
            with Image.open(io.BytesIO(image_bytes)) as image:
                # Paddle receives BGR, but coordinates remain those of the source image.
                array = np.asarray(image.convert("RGB"))[:, :, ::-1].copy()
            if script == "orientation":
                if orientation is None:
                    raise ValueError("Modello di orientamento non disponibile")
                result = list(orientation.predict(array, batch_size=1))[0].json["res"]
                send({"id": request["id"], "script": script, "angle": int(result["label_names"][0]),
                      "confidence": float(result["scores"][0])})
                continue
            if script not in engines:
                engines[script] = create_engine(script)
            output = list(engines[script].predict(array))
            if len(output) != 1:
                raise ValueError("Numero di pagine restituito inatteso")
            result = output[0].json["res"]
            texts, scores, polys = result["rec_texts"], result["rec_scores"], result["rec_polys"]
            boxes = [[[int(point[0]), int(point[1])] for point in poly] for poly in result["dt_polys"]]
            if len(texts) != len(scores) or len(texts) != len(polys):
                raise ValueError("Numero di righe OCR incoerente")
            lines = []
            for text, score, poly in zip(texts, scores, polys):
                if not str(text).strip():
                    continue
                points = [[int(p[0]), int(p[1])] for p in poly]
                if len(points) != 4:
                    raise ValueError("Coordinate OCR non valide")
                lines.append({"text": str(text), "score": float(score), "points": points})
            lines.sort(key=lambda item: (min(p[1] for p in item["points"]), min(p[0] for p in item["points"])))
            send({"id": request["id"], "script": script, "width": int(array.shape[1]), "height": int(array.shape[0]),
                  "detected": len(boxes), "boxes": boxes, "lines": lines})
        except Exception as exc:
            send({"id": request.get("id") if isinstance(request, dict) else None, "error": str(exc)})


if __name__ == "__main__":
    try:
        main()
    except Exception as exc:
        send({"ready": False, "error": str(exc)})
        sys.exit(1)
