"""Unit tests for CameraStream exponential-backoff reconnect, PersonTracker TTL, and BagObjectDetector."""

from __future__ import annotations

from dataclasses import dataclass
from types import SimpleNamespace
from typing import List
from unittest.mock import Mock

import numpy as np

from app.camera import CameraStream
from app.detector import YoloDetector
from app.object_detector import BagObjectDetector
from app.overlay import BackpackDisplay
from app.schemas import BoundingBoxModel, ObjectDetectionModel
from app.tracker import PersonTracker


class _FakeTensor:
    def __init__(self, data) -> None:
        self._data = data

    def cpu(self):
        return self

    def int(self):
        return _FakeTensor([int(x) for x in self._data])

    def tolist(self):
        return list(self._data)


class _FakeBoxes:
    def __init__(self, xyxy, conf, cls_ids, track_ids) -> None:
        self.xyxy = _FakeTensor(xyxy)
        self.conf = _FakeTensor(conf)
        self.cls = _FakeTensor(cls_ids)
        self.id = _FakeTensor(track_ids) if track_ids is not None else None

    def __len__(self) -> int:
        return len(self.xyxy._data)


@dataclass
class _FakeResult:
    boxes: _FakeBoxes


class _FakeCapture:
    def __init__(self, opened: bool, frames: List[tuple[bool, object]]) -> None:
        self._opened = opened
        self._frames = list(frames)
        self.released = False

    def isOpened(self) -> bool:
        return self._opened

    def set(self, _prop, _val) -> None:
        pass

    def read(self):
        if self._frames:
            return self._frames.pop(0)
        return (False, None)

    def release(self) -> None:
        self.released = True


def test_camera_stream_reconnects_with_exponential_backoff() -> None:
    sleeps: List[float] = []
    captures = [
        _FakeCapture(opened=False, frames=[]),
        _FakeCapture(opened=False, frames=[]),
        _FakeCapture(opened=True, frames=[(True, np.zeros((10, 10, 3), dtype=np.uint8))]),
    ]

    stream = CameraStream(
        source=0,
        initial_backoff_seconds=0.2,
        max_backoff_seconds=1.0,
        max_reconnect_attempts=3,
        sleep_fn=sleeps.append,
        capture_factory=lambda _src: captures.pop(0),  # type: ignore[arg-type]
    )

    assert stream.open() is True
    assert sleeps == [0.2, 0.4]
    ok, frame = stream.read_frame()
    assert ok is True
    assert frame is not None
    stream.release()


def test_person_tracker_forgets_expired_temporary_track_ids() -> None:
    now = [100.0]
    tracker = PersonTracker(confidence_threshold=0.40, track_ttl_seconds=5.0, clock=lambda: now[0])

    res1 = _FakeResult(
        boxes=_FakeBoxes(
            xyxy=[[10.0, 20.0, 110.0, 220.0]],
            conf=[0.91],
            cls_ids=[0],
            track_ids=[7],
        )
    )
    people = tracker.extract(res1, frame_width=640, frame_height=480)
    assert len(people) == 1
    assert people[0].trackId == 7
    assert tracker.active_track_count == 1

    # Advance past TTL -> temporary ID is forgotten automatically.
    now[0] = 106.0
    assert tracker.active_track_count == 0


def test_bag_object_detector_applies_per_class_thresholds() -> None:
    detector = BagObjectDetector(
        class_thresholds={"backpack": 0.35, "handbag": 0.50, "suitcase": 0.40}
    )
    res = _FakeResult(
        boxes=_FakeBoxes(
            xyxy=[
                [10.0, 10.0, 70.0, 90.0],    # backpack 0.40 -> pass
                [80.0, 10.0, 140.0, 90.0],   # handbag 0.45 -> below 0.50 -> skip
                [150.0, 10.0, 230.0, 110.0], # suitcase 0.60 -> pass
                [240.0, 10.0, 300.0, 200.0], # person -> ignored by bag detector
            ],
            conf=[0.40, 0.45, 0.60, 0.95],
            cls_ids=[24, 26, 28, 0],
            track_ids=[1, 2, 3, 4],
        )
    )

    bags = detector.extract(res, frame_width=640, frame_height=480)
    assert [b.className for b in bags] == ["backpack", "suitcase"]


def test_backpack_visible_before_tracker_confirmation_in_one_pass(monkeypatch) -> None:
    model = Mock()
    monkeypatch.setattr("app.detector.YOLO", lambda _: model)
    detector = YoloDetector(device="cpu")
    event, capture = model.add_callback.call_args.args
    assert event == "on_predict_postprocess_end"
    raw = _FakeResult(_FakeBoxes([[10, 10, 40, 50]], [0.6], [24], None))
    tracked = _FakeResult(_FakeBoxes([[90, 50, 180, 230]], [0.9], [0], [7]))

    def track(frame, **kwargs):
        predictor = SimpleNamespace(results=[raw])
        capture(predictor)
        predictor.results[0] = tracked
        return predictor.results

    model.track.side_effect = track
    output = detector.track_frame(np.zeros((480, 640, 3), dtype=np.uint8))
    model.track.assert_called_once()
    assert BagObjectDetector().extract(output.detections, 640, 480)[0].className == "backpack"
    assert PersonTracker().extract(output.result, 640, 480)[0].trackId == 7


def test_backpack_preview_holds_brief_misses_without_extending_expiry_or_changing_payload() -> None:
    display = BackpackDisplay()
    bag = ObjectDetectionModel(className="backpack", confidence=0.6,
                               boundingBox=BoundingBoxModel(x=10, y=10, width=40, height=50))
    assert display.update([bag], 1.0) == [bag]
    actual = []
    assert display.update(actual, 1.2) == [bag]
    assert actual == []
    assert BackpackDisplay().update([], 1.2) == []
    assert display.update([], 1.5) == []


def test_backpack_preview_replaces_overlapping_box_and_keeps_other_bag() -> None:
    display = BackpackDisplay()
    bag = ObjectDetectionModel(className="backpack", confidence=0.6,
                               boundingBox=BoundingBoxModel(x=10, y=10, width=40, height=50))
    other = bag.model_copy(update={"boundingBox": BoundingBoxModel(x=100, y=10, width=40, height=50)})
    display.update([bag, other], 1.0)
    fresh = bag.model_copy(update={"confidence": 0.8})
    assert display.update([fresh], 1.2) == [fresh, other]
    assert display.update([], 1.5) == [fresh]
