namespace UserManager.API.Application.Interfaces;

/// <summary>
/// ユーザーリポジトリのインターフェース。
/// </summary>
public interface IUserRepository
{
    /// <summary>
    /// 内部 UserId（PK）でユーザーを取得します。存在しない場合は null を返します。
    /// </summary>
    Task<User?> GetByIdAsync(Guid userId);

    /// <summary>
    /// Entra OID でユーザーを取得します。ログイン突合に使用します。存在しない場合は null を返します。
    /// </summary>
    Task<User?> GetByEntraObjectIdAsync(Guid entraObjectId);

    /// <summary>
    /// ユーザーを追加します。
    /// </summary>
    Task<User> CreateAsync(User user);

    /// <summary>
    /// ユーザーを更新します。
    /// </summary>
    Task<User> UpdateAsync(User user);

    /// <summary>
    /// メールアドレスでユーザーを取得します。存在しない場合は null を返します。
    /// </summary>
    Task<User?> GetByEmailAsync(string email);

    /// <summary>固定した DB 正規化規則で検索する。メールから identity を紐付けない。</summary>
    Task<User?> GetByNormalizedEmailAsync(string email);

    /// <summary>
    /// ユーザー一覧をページング取得します。登録日時の降順で返し、総件数も返します。
    /// </summary>
    Task<(IReadOnlyList<User> Items, int TotalCount)> GetPagedAsync(int page, int pageSize);

    /// <summary>
    /// アクティブ数（Status==Active かつ LastLoginAt が閾値以降）を算出します。
    /// </summary>
    Task<int> CountActiveAsync(DateTime threshold);

    /// <summary>
    /// 登録待ち（Pending）数を算出します。
    /// </summary>
    Task<int> CountPendingAsync();

    /// <summary>
    /// 指定ロールのユーザー数を算出します（最後の Admin 判定に使用）。
    /// </summary>
    Task<int> CountByRoleAsync(string role);

    /// <summary>
    /// ユーザーを削除します。所有データへのカスケードは行いません。
    /// </summary>
    Task DeleteAsync(User user);
}
