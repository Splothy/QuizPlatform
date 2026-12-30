namespace Domain.Accounts;

public static class AccountRoles
{
    public const string User = "User";
    public const string Admin = "Admin";
    public const string SuperAdmin = "SuperAdmin";
    public const string Administrators = Admin + "," + SuperAdmin;
}

public enum ProfileType { Teacher, Student, Personal }
