namespace Academy.Domain;

public static class ContactPhone
{
    // Contact information is optional. Validate syntax, not the existence of the number.
    public static bool IsValid(string? value)
    {
        var phone = value?.Trim() ?? "";
        if (phone.Length == 0) return true;
        if (phone.Length > 40 || phone[0] is not ('+' or '(' or >= '0' and <= '9')) return false;
        var digits = 0;
        var parentheses = false;
        var groupDigits = 0;
        for (var index = 0; index < phone.Length; index++)
        {
            var character = phone[index];
            if (character is >= '0' and <= '9') { digits++; if (parentheses) groupDigits++; }
            else if (character == '+' && index == 0) { }
            else if (character == '(' && !parentheses) { parentheses = true; groupDigits = 0; }
            else if (character == ')' && parentheses && groupDigits > 0) { parentheses = false; }
            else if (character is ' ' or '-') { }
            else return false;
        }
        return !parentheses && digits is >= 7 and <= 15 &&
            (phone[^1] is >= '0' and <= '9' or ')');
    }
}
