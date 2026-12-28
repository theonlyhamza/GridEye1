/** Area / camera layout, loaded from GET /api/camera so new rooms need no code change. */
export const AREAS = {};

export function setAreas(studyAreas = [], cameras = []) {
  Object.keys(AREAS).forEach(code => delete AREAS[code]);
  studyAreas.forEach(area => {
    const ids = cameras.filter(c => c.studyAreaId === area.studyAreaId).map(c => String(c.cameraId).toUpperCase());
    if (ids.length) AREAS[area.areaCode] = { name: area.name, cameras: ids };
  });
}

export function areaNameForCamera(cameraId) {
  const id = String(cameraId || "").toUpperCase();
  return Object.values(AREAS).find(a => a.cameras.includes(id))?.name || "Library";
}

export function camerasForFilter(filter) {
  return filter === "all" ? Object.values(AREAS).flatMap(a => a.cameras) : (AREAS[filter]?.cameras ?? []);
}
