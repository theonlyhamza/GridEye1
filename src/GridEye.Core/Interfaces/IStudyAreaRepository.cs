using GridEye.Core.Models;

namespace GridEye.Core.Interfaces;

/// <summary>
/// Data access contract for library study areas.
/// </summary>
public interface IStudyAreaRepository
{
    Task<StudyArea?> GetByIdAsync(int studyAreaId, CancellationToken cancellationToken = default);
    Task<StudyArea?> GetByCodeAsync(string areaCode, CancellationToken cancellationToken = default);
    Task<IReadOnlyList<StudyArea>> GetAllActiveAsync(CancellationToken cancellationToken = default);
    Task AddAsync(StudyArea studyArea, CancellationToken cancellationToken = default);
}
