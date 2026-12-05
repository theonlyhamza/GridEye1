"""Performance and evaluation metrics recorder for live monitoring and baseline benchmarks."""

from __future__ import annotations

import json
import time
from dataclasses import dataclass, field
from pathlib import Path
from typing import Dict, List, Optional


@dataclass
class FrameMetricSample:
    frame_number: int
    inference_ms: float
    people_count: int
    bags_count: int
    mean_person_confidence: float


@dataclass
class MetricsRecorder:
    """Measures processing FPS, inference latency, and detection counts without fabricating numbers."""

    report_interval_seconds: float = 2.0
    _interval_start: float = field(default_factory=time.perf_counter)
    _interval_frames: int = 0
    _interval_inference_ms: float = 0.0
    _current_fps: float = 0.0
    _samples: List[FrameMetricSample] = field(default_factory=list)

    @property
    def current_fps(self) -> float:
        return self._current_fps

    def record_frame(
        self,
        frame_number: int,
        inference_ms: float,
        people_count: int,
        bags_count: int,
        person_confidences: List[float],
        keep_samples: bool = False,
    ) -> Optional[Dict[str, float]]:
        """Record one processed frame and return an interval summary every report_interval_seconds."""
        self._interval_frames += 1
        self._interval_inference_ms += inference_ms

        if keep_samples:
            mean_conf = (
                sum(person_confidences) / len(person_confidences)
                if person_confidences
                else 0.0
            )
            self._samples.append(
                FrameMetricSample(
                    frame_number=frame_number,
                    inference_ms=inference_ms,
                    people_count=people_count,
                    bags_count=bags_count,
                    mean_person_confidence=mean_conf,
                )
            )

        elapsed = time.perf_counter() - self._interval_start
        if elapsed < self.report_interval_seconds:
            return None

        self._current_fps = self._interval_frames / elapsed
        avg_inf_ms = self._interval_inference_ms / max(1, self._interval_frames)
        inf_fps = (1000.0 / avg_inf_ms) if avg_inf_ms > 0 else 0.0

        summary = {
            "processing_fps": round(self._current_fps, 2),
            "avg_inference_ms": round(avg_inf_ms, 2),
            "inference_fps": round(inf_fps, 2),
        }

        self._interval_start = time.perf_counter()
        self._interval_frames = 0
        self._interval_inference_ms = 0.0
        return summary

    def summarize(self, scenario: str, total_elapsed_seconds: float) -> Dict[str, object]:
        """Compute summary statistics over all recorded samples for baseline reporting."""
        total_frames = len(self._samples)
        if total_frames == 0:
            return {
                "scenario": scenario,
                "frames": 0,
                "elapsedSeconds": round(total_elapsed_seconds, 3),
                "processingFps": 0.0,
                "avgInferenceMs": 0.0,
                "minInferenceMs": 0.0,
                "maxInferenceMs": 0.0,
                "avgPeopleCount": 0.0,
                "avgBagsCount": 0.0,
                "avgPersonConfidence": 0.0,
            }

        infs = [s.inference_ms for s in self._samples]
        confs = [s.mean_person_confidence for s in self._samples if s.people_count > 0]
        return {
            "scenario": scenario,
            "frames": total_frames,
            "elapsedSeconds": round(total_elapsed_seconds, 3),
            "processingFps": round(total_frames / max(0.001, total_elapsed_seconds), 2),
            "avgInferenceMs": round(sum(infs) / total_frames, 2),
            "minInferenceMs": round(min(infs), 2),
            "maxInferenceMs": round(max(infs), 2),
            "avgPeopleCount": round(sum(s.people_count for s in self._samples) / total_frames, 2),
            "avgBagsCount": round(sum(s.bags_count for s in self._samples) / total_frames, 2),
            "avgPersonConfidence": round(sum(confs) / len(confs), 3) if confs else 0.0,
        }

    def export_json(self, output_path: Path, scenario: str, total_elapsed_seconds: float) -> Dict[str, object]:
        summary = self.summarize(scenario, total_elapsed_seconds)
        output_path.parent.mkdir(parents=True, exist_ok=True)
        output_path.write_text(json.dumps(summary, indent=2), encoding="utf-8")
        return summary
