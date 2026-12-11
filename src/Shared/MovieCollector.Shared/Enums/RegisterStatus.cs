using System;
using System.Collections.Generic;
using System.Text;

namespace MovieCollector.Shared.Enums
{
    public enum RegisterStatus
    {
        /// <summary>
        /// 不明な状態を示します。
        /// </summary>
        Unknown,

        /// <summary>
        /// 操作が正常に完了したことを示します。
        /// </summary>
        Success,

        /// <summary>
        /// 失敗状態を示す値を取得します。
        /// </summary>
        Failure,

        /// <summary>
        /// このメンバーはスキップされたことを示します。
        /// </summary>
        Skipped
    }
}
