using System.Collections.Generic;

namespace MovieRegistry.Import.API.Application.DTOs
{
	/// <summary>行ごとのエラー情報。</summary>
	public sealed class CsvRowError
	{
		/// <summary>CSV の行番号（1 始まり、ヘッダーを含む場合はヘッダー行は 1）</summary>
		public int Line { get; set; }

		/// <summary>問題のある列名（不明な場合は null）</summary>
		public string? Column { get; set; }

		/// <summary>エラーメッセージ（日本語で返す）</summary>
		public string Message { get; set; } = string.Empty;
	}

	/// <summary>プレビュー応答 DTO。</summary>
	public sealed class CsvImportPreviewResponse
	{
		/// <summary>総行数（ヘッダーを含む）</summary>
		public int TotalRows { get; set; }

		/// <summary>有効な行数（保存可能と判定された行）</summary>
		public int ValidRows { get; set; }

		/// <summary>最大 N 件のパース済みサンプル（UI 表示用）</summary>
		public List<object> ParsedSamples { get; set; } = new();

		/// <summary>行ごとのエラー一覧</summary>
		public List<CsvRowError> Errors { get; set; } = new();
	}
}