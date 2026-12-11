using System.Collections.Generic;

namespace MovieRegistry.Import.API.Application.DTOs
{
	/// <summary>
	/// CSV テキストインポートのリクエスト DTO。
	/// </summary>
	public sealed class CsvImportRequest
	{
		/// <summary>CSV 全文（UI のテキスト貼り付け内容）</summary>
		public string Csv { get; set; } = string.Empty;

		/// <summary>区切り文字（既定 ','）</summary>
		public char Delimiter { get; set; } = ',';

		/// <summary>先頭行がヘッダーかどうか（既定 true）</summary>
		public bool HasHeader { get; set; } = true;

		/// <summary>重複検出時にスキップするか（既定 true）</summary>
		public bool SkipDuplicates { get; set; } = true;

		/// <summary>重複判定に使うキー名（例: externalId, title など）</summary>
		public string DuplicateKey { get; set; } = "externalId";

		/// <summary>同期処理ではなくバックグラウンドで処理するか</summary>
		public bool Async { get; set; } = false;

		/// <summary>先に解析とバリデーションのみ行う（保存しない）</summary>
		public bool DryRun { get; set; } = false;

		/// <summary>CSV の列名と DTO プロパティのマッピング（キー: CSV 列名, 値: DTO プロパティ名）</summary>
		public Dictionary<string, string> ColumnMappings { get; set; } = new();
	}
}