using System.Text.Json.Serialization;

namespace UserManager.API.Application.DTOs;

/// <summary>Firebase 管理経路のロール変更入力。</summary>
[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed class FirebaseAdminRoleUpdateDto
{
    /// <summary>変更後のアプリロール。</summary>
    public string? Role { get; init; }

    /// <summary>監査に記録する変更理由。</summary>
    public string? Reason { get; init; }
}
