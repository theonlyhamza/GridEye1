"""Evaluate YOLO11n + seat association predictions against hand-labeled ground truth.

Computes real Precision, Recall, F1-Score (IoU matching), Count Accuracy,
Seat State Accuracy, Mean Inference Time (ms), and Average FPS, and exports
JSON and Markdown summary tables for docs/report_template.md.
"""

from __future__ import annotations

import argparse
import json
import sys
import time
from dataclasses import dataclass
from pathlib import Path
from typing import Any, Dict, List, Optional, Sequence, Tuple

import cv2

SERVICE_ROOT = Path(__file__).resolve().parent.parent
if str(SERVICE_ROOT) not in sys.path:
    sys.path.insert(0, str(SERVICE_ROOT))

from app.config import load_config
from app.detector import YoloDetector
from app.object_detector import BagObjectDetector
from app.schemas import BoundingBoxModel
from app.seat_association import SeatRegion, associate_detections, load_seats_from_json
from app.tracker import PersonTracker


@dataclass(frozen=True)
class DetectionMetrics:
    true_positives: int
    false_positives: int
    false_negatives: int
    precision: float
    recall: float
    f1_score: float


def box_iou(a: BoundingBoxModel, b: BoundingBoxModel) -> float:
    """Compute IoU between two BoundingBoxModel boxes."""
    left = max(a.x, b.x)
    top = max(a.y, b.y)
    right = min(a.x + a.width, b.x + b.width)
    bottom = min(a.y + a.height, b.y + b.height)
    if right <= left or bottom <= top:
        return 0.0
    inter = (right - left) * (bottom - top)
    union = (a.width * a.height) + (b.width * b.height) - inter
    return inter / union if union > 0 else 0.0


def compute_prf1(tp: int, fp: int, fn: int) -> DetectionMetrics:
    """Compute Precision, Recall, and F1-Score from TP/FP/FN counts."""
    if tp + fp == 0 and fn == 0:
        precision, recall, f1 = 1.0, 1.0, 1.0
    else:
        precision = tp / (tp + fp) if (tp + fp) > 0 else 0.0
        recall = tp / (tp + fn) if (tp + fn) > 0 else 0.0
        f1 = (2.0 * precision * recall / (precision + recall)) if (precision + recall) > 0 else 0.0

    return DetectionMetrics(
        true_positives=tp,
        false_positives=fp,
        false_negatives=fn,
        precision=round(precision, 4),
        recall=round(recall, 4),
        f1_score=round(f1, 4),
    )


def match_boxes_for_frame(
    gt_boxes: Sequence[BoundingBoxModel],
    pred_boxes: Sequence[Tuple[BoundingBoxModel, float]],
    iou_threshold: float = 0.50,
) -> Tuple[int, int, int]:
    """Greedily match predicted (box, confidence) pairs to ground-truth boxes by IoU >= threshold."""
    sorted_preds = sorted(pred_boxes, key=lambda item: item[1], reverse=True)
    matched_gt: set[int] = set()
    tp = 0
    fp = 0

    for pred_box, _conf in sorted_preds:
        best_idx = -1
        best_iou = iou_threshold
        for idx, gt_box in enumerate(gt_boxes):
            if idx in matched_gt:
                continue
            iou = box_iou(pred_box, gt_box)
            if iou >= best_iou:
                best_iou = iou
                best_idx = idx

        if best_idx >= 0:
            matched_gt.add(best_idx)
            tp += 1
        else:
            fp += 1

    fn = len(gt_boxes) - len(matched_gt)
    return tp, fp, fn


def infer_seat_states(
    seats: Sequence[SeatRegion],
    people_seat_ids: Sequence[Optional[str]],
    bag_seat_ids: Sequence[Optional[str]],
) -> Dict[str, str]:
    """Derive single-frame observable seat states from seat associations."""
    occupied = {sid for sid in people_seat_ids if sid}
    bag_only = {sid for sid in bag_seat_ids if sid and sid not in occupied}

    states: Dict[str, str] = {}
    for seat in seats:
        if seat.seat_id in occupied:
            states[seat.seat_id] = "Occupied"
        elif seat.seat_id in bag_only:
            states[seat.seat_id] = "ItemsLeftBehind"
        else:
            states[seat.seat_id] = "Free"
    return states


def evaluate_predictions(
    ground_truth_frames: Sequence[Dict[str, Any]],
    predicted_frames: Sequence[Dict[str, Any]],
    iou_threshold: float = 0.50,
    inference_times_ms: Optional[Sequence[float]] = None,
    total_elapsed_seconds: Optional[float] = None,
) -> Dict[str, Any]:
    """Compute detection, count, seat-state, and runtime metrics from paired frames."""
    pred_by_key: Dict[str, Dict[str, Any]] = {}
    for idx, pf in enumerate(predicted_frames):
        key = str(pf.get("frameId") or pf.get("frameNumber") or idx)
        pred_by_key[key] = pf

    p_tp = p_fp = p_fn = 0
    b_tp = b_fp = b_fn = 0
    exact_count_matches = 0
    seat_total = 0
    seat_correct = 0

    for idx, gt in enumerate(ground_truth_frames):
        key = str(gt.get("frameId") or gt.get("frameNumber") or idx)
        pred = pred_by_key.get(key, {})

        gt_people = [_to_box(item) for item in gt.get("people", [])]
        pred_people = [(_to_box(item), float(item.get("confidence", 1.0))) for item in pred.get("people", [])]
        tp, fp, fn = match_boxes_for_frame(gt_people, pred_people, iou_threshold=iou_threshold)
        p_tp += tp
        p_fp += fp
        p_fn += fn

        if len(gt_people) == len(pred_people):
            exact_count_matches += 1

        gt_bags = [_to_box(item) for item in gt.get("bags", [])]
        pred_bags = [(_to_box(item), float(item.get("confidence", 1.0))) for item in pred.get("bags", [])]
        btp, bfp, bfn = match_boxes_for_frame(gt_bags, pred_bags, iou_threshold=iou_threshold)
        b_tp += btp
        b_fp += bfp
        b_fn += bfn

        gt_states = gt.get("seatStates", {})
        pred_states = pred.get("seatStates", {})
        for seat_id, expected_state in gt_states.items():
            seat_total += 1
            if str(pred_states.get(seat_id, "")).lower() == str(expected_state).lower():
                seat_correct += 1

    person_metrics = compute_prf1(p_tp, p_fp, p_fn)
    bag_metrics = compute_prf1(b_tp, b_fp, b_fn)

    total_frames = len(ground_truth_frames)
    count_accuracy = round(exact_count_matches / total_frames, 4) if total_frames > 0 else 0.0
    seat_accuracy = round(seat_correct / seat_total, 4) if seat_total > 0 else None

    mean_inf_ms = (
        round(sum(inference_times_ms) / len(inference_times_ms), 2)
        if inference_times_ms
        else None
    )
    avg_fps = (
        round(total_frames / total_elapsed_seconds, 2)
        if total_elapsed_seconds and total_elapsed_seconds > 0 and total_frames > 0
        else None
    )

    return {
        "framesEvaluated": total_frames,
        "iouThreshold": iou_threshold,
        "personDetection": {
            "tp": person_metrics.true_positives,
            "fp": person_metrics.false_positives,
            "fn": person_metrics.false_negatives,
            "precision": person_metrics.precision,
            "recall": person_metrics.recall,
            "f1Score": person_metrics.f1_score,
        },
        "bagDetection": {
            "tp": bag_metrics.true_positives,
            "fp": bag_metrics.false_positives,
            "fn": bag_metrics.false_negatives,
            "precision": bag_metrics.precision,
            "recall": bag_metrics.recall,
            "f1Score": bag_metrics.f1_score,
        },
        "personCountAccuracy": count_accuracy,
        "seatStateAccuracy": seat_accuracy,
        "seatLabelsEvaluated": seat_total,
        "meanInferenceMs": mean_inf_ms,
        "averageFps": avg_fps,
    }


def format_markdown_report(summary: Dict[str, Any]) -> str:
    """Format evaluation metrics as a Markdown table ready for docs/report_template.md."""
    p = summary["personDetection"]
    b = summary["bagDetection"]
    seat_acc = f"{summary['seatStateAccuracy'] * 100:.2f}%" if summary["seatStateAccuracy"] is not None else "N/A"
    mean_inf = f"{summary['meanInferenceMs']} ms" if summary["meanInferenceMs"] is not None else "N/A"
    avg_fps = f"{summary['averageFps']}" if summary["averageFps"] is not None else "N/A"

    lines = [
        "### GridEye Measured ML Evaluation Summary",
        "",
        f"- **Frames Evaluated:** {summary['framesEvaluated']} (IoU threshold: {summary['iouThreshold']})",
        f"- **Person Count Exact Accuracy:** {summary['personCountAccuracy'] * 100:.2f}%",
        f"- **Seat State Accuracy:** {seat_acc} ({summary['seatLabelsEvaluated']} seat labels)",
        f"- **Mean Inference Time:** {mean_inf}",
        f"- **Average Processing FPS:** {avg_fps}",
        "",
        "| Target | TP | FP | FN | Precision | Recall | F1-Score |",
        "|---|---:|---:|---:|---:|---:|---:|",
        f"| Person | {p['tp']} | {p['fp']} | {p['fn']} | {p['precision']:.4f} | {p['recall']:.4f} | {p['f1Score']:.4f} |",
        f"| Bag (backpack/handbag/suitcase) | {b['tp']} | {b['fp']} | {b['fn']} | {b['precision']:.4f} | {b['recall']:.4f} | {b['f1Score']:.4f} |",
    ]
    return "\n".join(lines)


def _to_box(item: Dict[str, Any]) -> BoundingBoxModel:
    if "boundingBox" in item and isinstance(item["boundingBox"], dict):
        b = item["boundingBox"]
        return BoundingBoxModel(x=int(b["x"]), y=int(b["y"]), width=int(b["width"]), height=int(b["height"]))
    return BoundingBoxModel(x=int(item["x"]), y=int(item["y"]), width=int(item["width"]), height=int(item["height"]))


def run_model_on_images(
    gt_frames: Sequence[Dict[str, Any]],
    images_dir: Path,
    seats: Sequence[SeatRegion],
) -> Tuple[List[Dict[str, Any]], List[float], float]:
    cfg = load_config()
    min_conf = min(cfg.person_confidence, *cfg.bag_thresholds.values())

    detector = YoloDetector(model_path=cfg.model_path, imgsz=cfg.imgsz)
    tracker = PersonTracker(confidence_threshold=cfg.person_confidence, track_ttl_seconds=cfg.track_ttl_seconds)
    bag_detector = BagObjectDetector(class_thresholds=cfg.bag_thresholds)

    predicted_frames: List[Dict[str, Any]] = []
    inference_times: List[float] = []
    start = time.perf_counter()

    for gt in gt_frames:
        frame_id = str(gt["frameId"])
        img_path = images_dir / frame_id
        frame = cv2.imread(str(img_path))
        if frame is None:
            raise FileNotFoundError(f"Could not read labeled image: {img_path}")

        h, w = frame.shape[:2]
        inf = detector.track_frame(frame, min_conf=min_conf)
        inference_times.append(inf.inference_ms)

        raw_people = tracker.extract(inf.result, w, h)
        raw_bags = bag_detector.extract(inf.detections, w, h)
        people, bags = associate_detections(
            raw_people,
            raw_bags,
            seats,
            person_overlap_threshold=cfg.seat_overlap_threshold,
            bag_iou_threshold=cfg.bag_iou_threshold,
        )

        seat_states = infer_seat_states(
            seats,
            [p.seatId for p in people],
            [b.seatId for b in bags],
        )

        predicted_frames.append(
            {
                "frameId": frame_id,
                "frameNumber": gt.get("frameNumber"),
                "people": [p.model_dump() for p in people],
                "bags": [b.model_dump() for b in bags],
                "seatStates": seat_states,
            }
        )

    elapsed = time.perf_counter() - start
    return predicted_frames, inference_times, elapsed


def main() -> None:
    parser = argparse.ArgumentParser(description="Evaluate GridEye YOLO11n predictions against ground truth.")
    parser.add_argument("--ground-truth", required=True, type=Path, help="Path to hand-labeled ground truth JSON.")
    parser.add_argument("--predictions", type=Path, default=None, help="Optional precomputed predictions JSON.")
    parser.add_argument("--images-dir", type=Path, default=None, help="Directory of labeled frame images (when running YOLO directly).")
    parser.add_argument("--seats", type=Path, default=None, help="Optional calibrated seats JSON file.")
    parser.add_argument("--iou", type=float, default=0.50, help="IoU matching threshold (default: 0.50).")
    parser.add_argument("--out-json", type=Path, default=None, help="Optional JSON metrics export path.")
    parser.add_argument("--out-md", type=Path, default=None, help="Optional Markdown summary export path.")
    args = parser.parse_args()

    gt_data = json.loads(args.ground_truth.read_text(encoding="utf-8"))
    gt_frames = gt_data.get("frames", [])

    if args.predictions is not None:
        pred_data = json.loads(args.predictions.read_text(encoding="utf-8"))
        pred_frames = pred_data.get("frames", pred_data if isinstance(pred_data, list) else [])
        summary = evaluate_predictions(gt_frames, pred_frames, iou_threshold=args.iou)
    elif args.images_dir is not None:
        seats = load_seats_from_json(args.seats) if args.seats else []
        pred_frames, inf_times, elapsed = run_model_on_images(gt_frames, args.images_dir, seats)
        summary = evaluate_predictions(
            gt_frames,
            pred_frames,
            iou_threshold=args.iou,
            inference_times_ms=inf_times,
            total_elapsed_seconds=elapsed,
        )
    else:
        raise SystemExit("Provide either --predictions or --images-dir.")

    markdown = format_markdown_report(summary)
    print(markdown)

    if args.out_json is not None:
        args.out_json.parent.mkdir(parents=True, exist_ok=True)
        args.out_json.write_text(json.dumps(summary, indent=2), encoding="utf-8")

    if args.out_md is not None:
        args.out_md.parent.mkdir(parents=True, exist_ok=True)
        args.out_md.write_text(markdown, encoding="utf-8")


if __name__ == "__main__":
    main()
