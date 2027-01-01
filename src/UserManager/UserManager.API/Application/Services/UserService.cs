using DotNext;
using UserManager.API.Application.Interfaces;
using UserManager.API.Application.Mappers;
using UserManager.API.Infrastructures.Repository;

namespace UserManager.API.Application.Services;

/// <summary>
/// ユーザーに関するビジネスロジックを提供するサービスクラス。
/// </summary>
public partial class UserService : IUserService
{
    private readonly ILogger<UserService> _logger;
    private readonly IUserRepository _userRepository;
    private readonly UserMapper _mapper;
    private readonly IThumbnailStorageService _thumbnailStorage;

    private readonly UserDataSession _db;
    private readonly LocalDocumentAuthorization _documents;

    /// <summary>プロフィールと画像の永続化に使う依存関係を受け取る。</summary>
    public UserService(ILogger<UserService> logger, IUserRepository userRepository, UserMapper mapper, IThumbnailStorageService thumbnailStorage,
        UserDataSession db, LocalDocumentAuthorization documents)
    {
        _logger = logger;
        _userRepository = userRepository;
        _mapper = mapper;
        _thumbnailStorage = thumbnailStorage;
        _db = db;
        _documents = documents;
    }

    /// <summary>
    /// 内部 UserId（PK）でユーザーを取得します。未登録の場合は null を返します。
    /// </summary>
    public async Task<Result<UserDto?>> GetByIdAsync(Guid userId)
    {
        try
        {
            var user = await _userRepository.GetByIdAsync(userId).ConfigureAwait(false);
            return Result.FromValue<UserDto?>(user == null ? null : _mapper.ToDto(user));
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "ユーザー取得中にエラーが発生しました。UserId={UserId}", userId);
            return Result.FromException<UserDto?>(ex);
        }
    }
}
