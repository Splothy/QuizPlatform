using System.Text.Json;
using Application.Administration;
using Application.Common.Interfaces.Services;
using Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace Infrastructure.Administration;

public sealed class SettingsService(ApplicationDbContext db, ICurrentAccount actor, AdminAudit audit) : ISettingsService
{
    public async Task<SettingsInput> GetAsync(CancellationToken token)
    {
        var s = await db.PlatformSettings.AsNoTracking().SingleAsync(token);
        return new(new(s.QuizLimit, s.QuestionLimit, s.StorageMb, s.PlayerLimit),
            new(s.MaxAdminQuizzes, s.MaxAdminQuestions, s.MaxAdminStorageMb, s.MaxAdminPlayers),
            s.ConcurrentGames, s.InvitationDays, s.DetailRetentionDays, s.RegistrationEnabled, s.Maintenance, s.LoginAttempts, s.LockoutMinutes);
    }

    public async Task SaveAsync(SettingsInput input, CancellationToken token)
    {
        if (!actor.IsSuperAdmin) throw AdminException.Forbidden();
        var defaults = input.Defaults;
        var max = input.AdminMaximum;
        var error = AdminException.Invalid("All global limits are required.");
        var settings = await db.PlatformSettings.SingleAsync(token);
        settings.QuizLimit = defaults.QuizLimit ?? throw error;
        settings.QuestionLimit = defaults.QuestionLimit ?? throw error;
        settings.StorageMb = defaults.StorageMb ?? throw error;
        settings.PlayerLimit = defaults.PlayerLimit ?? throw error;
        settings.MaxAdminQuizzes = max.QuizLimit ?? throw error;
        settings.MaxAdminQuestions = max.QuestionLimit ?? throw error;
        settings.MaxAdminStorageMb = max.StorageMb ?? throw error;
        settings.MaxAdminPlayers = max.PlayerLimit ?? throw error;
        settings.ConcurrentGames = input.ConcurrentGames;
        settings.InvitationDays = input.InvitationDays;
        settings.DetailRetentionDays = input.DetailRetentionDays;
        settings.LoginAttempts = input.LoginAttempts;
        settings.LockoutMinutes = input.LockoutMinutes;
        settings.RegistrationEnabled = input.RegistrationEnabled;
        settings.Maintenance = input.Maintenance;
        audit.Record("settings.update", details: JsonSerializer.Serialize(input));
        await db.SaveChangesAsync(token);
    }
}
