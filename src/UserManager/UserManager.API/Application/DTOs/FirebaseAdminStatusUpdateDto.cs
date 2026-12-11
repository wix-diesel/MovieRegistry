using System.Text.Json.Serialization;

namespace UserManager.API.Application.DTOs;

/// <summary>Firebase 管理経路の利用状態変更入力。</summary>
[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed class FirebaseAdminStatusUpdateDto
{
    /// <summary>要求する利用状態（Suspended または Active）。</summary>
    public string? Status { get; init; }

    /// <summary>監査に記録する変更理由。</summary>
    public string? Reason { get; init; }
}
