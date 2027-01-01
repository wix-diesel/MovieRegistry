namespace UserManager.API.Domain.Entities;

// 中断後も対象の内部 ID の集合と基準時刻を照合する。
internal sealed record InitialExemptionPreparation(string UserSetHash, DateTime CapturedAt);
