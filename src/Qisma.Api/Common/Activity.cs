using System.Text.Json;
using Qisma.Api.Domain;
using Qisma.Api.Infrastructure;

namespace Qisma.Api.Common;

public static class ActivityLog
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    /// <summary>Adds a history line to the same unit of work, so it's saved (or not) with the change it describes.</summary>
    public static void Record(QismaDbContext db, Guid groupId, GroupMember? actor, string kind, object data, DateTimeOffset at) =>
        db.Activity.Add(new ActivityEntry
        {
            GroupId = groupId,
            ActorUserId = actor?.UserId,
            ActorName = actor?.DisplayName ?? "Someone",
            Kind = kind,
            Data = JsonSerializer.Serialize(data, Json),
            At = at,
        });
}
