using System.Text.Json.Serialization;

namespace UserManager.API.Application.DTOs;

/// <summary>Firebase 管理経路の論理削除入力。</summary>
[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed class FirebaseAdminUserDeleteDto
{
    /// <summary>監査に記録する削除理由。</summary>
    public string? Reason { get; init; }
}
