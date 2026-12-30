using Application.Accounts;

namespace Infrastructure.Services;

public abstract class AccountEmail : IAccountEmail
{
    public Task SendAsync(string email, string code, bool resetPassword, CancellationToken cancellationToken)
    {
        var subject = resetPassword ? "Reset password" : "Verify email";
        var content = resetPassword ? "Код відновлення пароля" : "Код підтвердження пошти";
        return SendMessageAsync(email, subject, $"{content} — {code}. Діє 10 хвилин.", cancellationToken);
    }

    public Task SendInvitationAsync(string email, Guid id, string code, CancellationToken token)
        => SendMessageAsync(email, "Quiboo invitation",
            $"Вас запрошено до Quiboo. Номер заявки {id}. Код {code} діє 10 хвилин. " +
            "Задайте власний пароль під час підтвердження. Не передавайте код іншим.", token);

    public Task SendChangeCodeAsync(string email, string code, bool currentAddress, CancellationToken token)
    {
        var address = currentAddress ? "поточної" : "нової";
        return SendMessageAsync(email, "Confirm email change",
            $"Зміна пошти Quiboo. Код для {address} адреси — {code}. Діє 10 хвилин. " +
            "Не передавайте код іншим. Якщо ви не змінювали пошту, проігноруйте лист.", token);
    }

    public Task NotifyEmailChangedAsync(string email, CancellationToken token)
        => SendMessageAsync(email, "Email changed",
            "Адресу входу в Quiboo змінено. Попередні сеанси завершено. " +
            "Якщо ви цього не робили, зверніться до адміністратора.", token);

    public Task NotifyPasswordChangedAsync(string email, CancellationToken cancellationToken)
        => SendMessageAsync(email, "Password changed",
            "Пароль Quiboo змінено. Якщо ви цього не робили, негайно відновіть доступ.", cancellationToken);

    protected abstract Task SendMessageAsync(string email, string subject, string text, CancellationToken cancellationToken);
}
