namespace MovieRegistry.Import.API.Application.Services;

internal sealed class ImportPayloadTooLargeException()
    : Exception("インポート入力の保存サイズが上限を超えています。");
