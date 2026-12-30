using Application.Accounts.Commands;

namespace Application.Accounts;

public sealed record DeletionPreview(bool Owner, bool ActiveGameOrAttempt, int QuizzesToTrash, int AlreadyInTrash,
    int QuizRecoveryHours = 24, int AccountRecoveryDays = 30, bool KeepResultsInOtherQuizzes = true,
    bool KeepAttributionOnCopies = true, bool KeepFullNameInPrivateReports = true)
{
    public bool CanDelete => !Owner && !ActiveGameOrAttempt;
}

public interface IAccountManagement
{
    Task<string> SuggestAsync(string firstName, CancellationToken token);
    Task<DeletionPreview> PreviewAsync(CancellationToken token);
    Task<AccountResult> EditAsync(UpdateProfile input, CancellationToken token);
    Task<AccountResult> RequestAsync(RequestEmailChange input, CancellationToken token);
    Task<AccountResult> ConfirmAsync(ConfirmEmailChange input, CancellationToken token);
    Task<AccountResult> DeleteAsync(DeleteMyAccount input, CancellationToken token);
    Task<AccountResult> RestoreAsync(RestoreMyAccount input, CancellationToken token);
}
