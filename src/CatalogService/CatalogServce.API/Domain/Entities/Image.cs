using System;
using System.Collections.Generic;
using System.Text;

namespace MovieRegistry.Catalog.API.Domain.Entities
{
    public class Image
    {
        public long Id { get; set; }
        /// <summary>原本と結果を関連付ける再利用しないジョブキー。</summary>
        public string? ProcessingKey { get; set; }


        /// <summary>画像変換の状態（Ready / Pending / Failed）。既存画像は Ready として扱います。</summary>
        public string ProcessingStatus { get; set; } = "Ready";
        /// <summary>変換失敗時に表示するメッセージ。</summary>
        public string? ProcessingError { get; set; }


        /// <summary>
        /// 画像のURLまたはパス
        /// </summary>
        public string Path { get; set; } = String.Empty;

        /// <summary>
        /// 画像の説明（任意）
        /// </summary>
        public string? Description { get; set; }

        /// <summary>
        /// 画像の保存元（LocalStorage または External）。
        /// </summary>
        public ImageSource Source { get; set; } = ImageSource.External;

        public DateTime CreatedAt { get; set; } = DateTime.UtcNow;

        public DateTime UpdatedAt { get; set; } = DateTime.UtcNow;

        public long? MovieId { get; set; }
        public Movie? Movie { get; set; }

        public long? PersonId { get; set; }
        public Person? Person { get; set; }
    }
}

