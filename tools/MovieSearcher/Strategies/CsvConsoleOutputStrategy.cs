using System.Text;
using CsvHelper;

namespace MovieSearcher.Strategies;

/// <summary>
/// 映画検索結果を標準出力へ CSV 形式で書き出す戦略。
/// </summary>
public sealed class CsvConsoleOutputStrategy : IMovieOutputStrategy, IDisposable
{
	private const string TitleColumnName = "タイトル";

	private readonly TextWriter _writer;
	private readonly bool _ownsWriter;
	private bool _headerWritten;
	private string? _firstExternalIdColumnName;

	/// <summary>
	/// 標準出力（UTF-8 BOMなし）を使う <see cref="CsvConsoleOutputStrategy"/> の新しいインスタンスを生成する。
	/// </summary>
	public CsvConsoleOutputStrategy()
		: this(new StreamWriter(Console.OpenStandardOutput(), new UTF8Encoding(encoderShouldEmitUTF8Identifier: false), leaveOpen: true), ownsWriter: true)
	{
	}

	/// <summary>
	/// テスト等で任意の <see cref="TextWriter"/> を注入する <see cref="CsvConsoleOutputStrategy"/> の新しいインスタンスを生成する。
	/// </summary>
	public CsvConsoleOutputStrategy(TextWriter writer)
		: this(writer, ownsWriter: false)
	{
	}

	private CsvConsoleOutputStrategy(TextWriter writer, bool ownsWriter)
	{
		_writer = writer;
		_ownsWriter = ownsWriter;
	}

	/// <inheritdoc />
	public void Dispose()
	{
		if (_ownsWriter)
		{
			_writer.Dispose();
		}
	}

	/// <inheritdoc />
	public void WriteResult(string title, string? externalId, string externalIdColumnName)
	{
		var config = new CsvWriterOptions
		{
			NewLine = "\r\n",
			Quoting = CsvQuoting.WhenNeededOrWhitespace
		};

		using var csv = CsvWriter.Create(_writer, config, leaveOpen: true);

		if (!_headerWritten)
		{
			_firstExternalIdColumnName = externalIdColumnName;
			csv.WriteField(TitleColumnName);
			csv.WriteField(externalIdColumnName);
			csv.EndRecord();
			_headerWritten = true;
		}
		else if (_firstExternalIdColumnName != externalIdColumnName)
		{
			throw new InvalidOperationException(
				$"externalIdColumnName が最初の呼び出し（'{_firstExternalIdColumnName}'）と異なります: '{externalIdColumnName}'");
		}

		csv.WriteField(title);
		csv.WriteField(externalId ?? string.Empty);
		csv.EndRecord();
	}
}
