namespace MovieCollector.Shared.DTOs
{
    /// <summary>
    /// ユーザー情報を表す DTO。
    /// </summary>
    public class UserDto
    {
        public Guid UserId { get; set; }

        public string Email { get; set; } = string.Empty;

        public string UserName { get; set; } = string.Empty;
    }

    /// <summary>
    /// ユーザー登録リクエストを表す DTO。
    /// </summary>
    public class UserCreateDto
    {
        public string UserName { get; set; } = string.Empty;
    }

    /// <summary>
    /// ユーザー名更新リクエストを表す DTO。
    /// </summary>
    public class UserUpdateDto
    {
        public string UserName { get; set; } = string.Empty;
    }
}
