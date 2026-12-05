"""Unit tests for Precision, Recall, F1-Score, and seat-state accuracy in tools/evaluate_ml.py."""

from __future__ import annotations

import pytest

from app.schemas import BoundingBoxModel
from app.seat_association import SeatRegion
from tools.evaluate_ml import (
    compute_prf1,
    evaluate_predictions,
    format_markdown_report,
    infer_seat_states,
    match_boxes_for_frame,
)


def test_compute_prf1_exact_values() -> None:
    metrics = compute_prf1(tp=4, fp=1, fn=3)
    assert metrics.precision == pytest.approx(0.8, abs=1e-4)
    assert metrics.recall == pytest.approx(4 / 7, abs=1e-4)
    expected_f1 = 2 * 0.8 * (4 / 7) / (0.8 + (4 / 7))
    assert metrics.f1_score == pytest.approx(expected_f1, abs=1e-4)


def test_compute_prf1_empty_perfect_and_zero_cases() -> None:
    empty_ok = compute_prf1(0, 0, 0)
    assert (empty_ok.precision, empty_ok.recall, empty_ok.f1_score) == (1.0, 1.0, 1.0)

    missed_all = compute_prf1(0, 0, 2)
    assert (missed_all.precision, missed_all.recall, missed_all.f1_score) == (0.0, 0.0, 0.0)


def test_match_boxes_for_frame_enforces_one_to_one_iou_matching() -> None:
    gt = [
        BoundingBoxModel(x=100, y=100, width=100, height=200),
        BoundingBoxModel(x=300, y=100, width=100, height=200),
    ]
    preds = [
        # Duplicate prediction over first GT box -> 1 TP + 1 FP
        (BoundingBoxModel(x=105, y=100, width=100, height=200), 0.95),
        (BoundingBoxModel(x=110, y=105, width=100, height=200), 0.80),
        # No match for second GT box -> 1 FN
    ]

    tp, fp, fn = match_boxes_for_frame(gt, preds, iou_threshold=0.50)
    assert (tp, fp, fn) == (1, 1, 1)


def test_infer_seat_states_distinguishes_occupied_bag_only_and_free() -> None:
    seats = [
        SeatRegion(seat_id="A1", x=0, y=0, width=100, height=100),
        SeatRegion(seat_id="A2", x=120, y=0, width=100, height=100),
        SeatRegion(seat_id="A3", x=240, y=0, width=100, height=100),
    ]

    states = infer_seat_states(seats, people_seat_ids=["A1"], bag_seat_ids=["A1", "A2"])
    assert states == {
        "A1": "Occupied",
        "A2": "ItemsLeftBehind",
        "A3": "Free",
    }


def test_evaluate_predictions_aggregates_metrics_and_formats_markdown() -> None:
    gt_frames = [
        {
            "frameId": "f1.jpg",
            "people": [{"x": 100, "y": 80, "width": 100, "height": 200}],
            "bags": [{"className": "backpack", "x": 260, "y": 150, "width": 60, "height": 80}],
            "seatStates": {"A1": "Occupied", "A2": "ItemsLeftBehind"},
        },
        {
            "frameId": "f2.jpg",
            "people": [
                {"x": 100, "y": 80, "width": 100, "height": 200},
                {"x": 400, "y": 80, "width": 100, "height": 200},
            ],
            "bags": [],
            "seatStates": {"A1": "Occupied", "A2": "Free"},
        },
    ]

    pred_frames = [
        {
            "frameId": "f1.jpg",
            "people": [{"x": 102, "y": 82, "width": 98, "height": 196, "confidence": 0.94}],
            "bags": [{"className": "backpack", "x": 262, "y": 152, "width": 58, "height": 78, "confidence": 0.90}],
            "seatStates": {"A1": "Occupied", "A2": "ItemsLeftBehind"},
        },
        {
            "frameId": "f2.jpg",
            # Predicts 1 of 2 people + 1 false positive far away
            "people": [
                {"x": 100, "y": 80, "width": 100, "height": 200, "confidence": 0.91},
                {"x": 10, "y": 10, "width": 40, "height": 80, "confidence": 0.55},
            ],
            "bags": [],
            "seatStates": {"A1": "Occupied", "A2": "Occupied"},
        },
    ]

    summary = evaluate_predictions(
        gt_frames,
        pred_frames,
        iou_threshold=0.50,
        inference_times_ms=[20.0, 24.0],
        total_elapsed_seconds=0.2,
    )

    # People: f1=1TP, f2=1TP+1FP+1FN => TP=2, FP=1, FN=1 => P=2/3, R=2/3, F1=2/3
    assert summary["personDetection"]["tp"] == 2
    assert summary["personDetection"]["fp"] == 1
    assert summary["personDetection"]["fn"] == 1
    assert summary["personDetection"]["precision"] == pytest.approx(0.6667, abs=1e-4)
    assert summary["personDetection"]["recall"] == pytest.approx(0.6667, abs=1e-4)
    assert summary["personDetection"]["f1Score"] == pytest.approx(0.6667, abs=1e-4)

    # Bags: TP=1, FP=0, FN=0 => 1.0
    assert summary["bagDetection"]["f1Score"] == 1.0

    # Counts: f1 (1==1), f2 (2==2) => 1.0
    assert summary["personCountAccuracy"] == 1.0

    # Seat states: 3 of 4 correct => 0.75
    assert summary["seatStateAccuracy"] == pytest.approx(0.75, abs=1e-4)
    assert summary["meanInferenceMs"] == 22.0
    assert summary["averageFps"] == 10.0

    md = format_markdown_report(summary)
    assert "| Person | 2 | 1 | 1 | 0.6667 | 0.6667 | 0.6667 |" in md
    assert "Seat State Accuracy:** 75.00%" in md
