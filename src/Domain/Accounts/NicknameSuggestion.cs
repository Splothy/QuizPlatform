using System.Text;

namespace Domain.Accounts;

public static class NicknameSuggestion
{
    // Transliteration is only a suggestion. User-selected nicknames keep their original alphabet.
    public static string FromName(string name)
    {
        var source = name.Trim().Normalize();
        if (!source.Any(letter => letter is >= '\u0400' and <= '\u04ff')) return source;
        var result = new StringBuilder();
        var initial = true;
        foreach (var letter in source)
        {
            var latin = char.ToLowerInvariant(letter) switch
            {
                'а' => "a", 'б' => "b", 'в' => "v", 'г' => "h", 'ґ' => "g", 'д' => "d",
                'е' => "e", 'є' => initial ? "ye" : "ie", 'ж' => "zh", 'з' => "z",
                'и' => "y", 'і' => "i", 'ї' => initial ? "yi" : "i", 'й' => initial ? "y" : "i",
                'к' => "k", 'л' => "l", 'м' => "m", 'н' => "n", 'о' => "o", 'п' => "p",
                'р' => "r", 'с' => "s", 'т' => "t", 'у' => "u", 'ф' => "f", 'х' => "kh",
                'ц' => "ts", 'ч' => "ch", 'ш' => "sh", 'щ' => "shch", 'ь' or '’' or '\'' => "",
                'ю' => initial ? "yu" : "iu", 'я' => initial ? "ya" : "ia",
                _ => letter.ToString()
            };
            if (latin.Length == 0) continue;
            if (char.IsUpper(letter)) latin = char.ToUpperInvariant(latin[0]) + latin[1..];
            result.Append(latin);
            initial = char.IsWhiteSpace(letter) || letter == '-';
        }
        return result.Length == 0 ? "Player" : result.ToString();
    }
}
