using System;

namespace MovieRegistry.Catalog.API.Application.Common
{
    /// <summary>
    /// 既に存在する資源と重複する追加・変更を行おうとした場合の競合（HTTP 409 相当）を表す例外。
    /// </summary>
    public class ConflictException : Exception
    {
        /// <summary>
        /// 指定したメッセージで競合例外を生成します。
        /// </summary>
        /// <param name="message">競合の内容を表すメッセージ。</param>
        public ConflictException(string message) : base(message)
        {
        }
    }
}
