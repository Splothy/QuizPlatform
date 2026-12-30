namespace Domain.Administration;

public sealed class PlatformSettings
{
    public int Id { get; init; } = 1;
    public int QuizLimit { get; set; } = 5;
    public int QuestionLimit { get; set; } = 50;
    public int StorageMb { get; set; } = 10;
    public int PlayerLimit { get; set; } = 50;
    public int MaxAdminQuizzes { get; set; } = 20;
    public int MaxAdminQuestions { get; set; } = 100;
    public int MaxAdminStorageMb { get; set; } = 50;
    public int MaxAdminPlayers { get; set; } = 100;
    public int ConcurrentGames { get; set; } = 5;
    public int InvitationDays { get; set; } = 30;
    public int DetailRetentionDays { get; set; } = 30;
    public int LoginAttempts { get; set; } = 5;
    public int LockoutMinutes { get; set; } = 15;
    public bool RegistrationEnabled { get; set; } = true;
    public bool Maintenance { get; set; }
}
