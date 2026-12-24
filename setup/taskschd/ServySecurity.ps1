#Requires -Version 5.1

<#
.SYNOPSIS
    Masks sensitive credentials and keys in a given text string.

.DESCRIPTION
    Uses a lookaround-based regular expression to identify and mask sensitive
    configuration keys or environment variable names without destroying the
    surrounding text or original separators. The credentials of a URL
    (scheme://user:password@host) are masked as well, whatever the key is.

    Maintained in strict parity with the Servy.Service C# MaskingRegex implementation
    (src/Servy.Service/Helpers/ServiceHelper.cs) to ensure logs and email notifications
    have identical redaction behavior.

.PARAMETER Text
    The raw string (e.g., an email body, notification text, or log message) to be scrubbed.

.PARAMETER TimeoutMs
    Regex match timeout in milliseconds (default: 2000 ms).

.EXAMPLE
    $safeBody = Protect-SensitiveString -Text "API_KEY: my-secret-token"
    # Returns: "API_KEY: ********"

.EXAMPLE
    $safeBody = Protect-SensitiveString -Text "myapp.exe --password mysecret"
    # Returns: "myapp.exe --password ********"

.NOTES
    Author      : Akram El Assas
    Project     : Servy
#>
function Protect-SensitiveString {
    [CmdletBinding()]
    param(
        [Parameter(Mandatory=$false)]
        [string]$Text,

        [Parameter(Mandatory=$false)]
        # Parity: AppConfig.InputRegexTimeoutMs (src/Servy.Core/Config/AppConfig.cs). Keep equal.
        [int]$TimeoutMs = 2000
    )

    if ([string]::IsNullOrWhiteSpace($Text)) { return $Text }

    # A collection of keywords used to identify potentially sensitive information.
    #
    # WARNING: keep in sync with the parity twin in:
    #    src/Servy.Service/Helpers/ServiceHelper.cs (LooseKeyWords / StrictKeyWords) - same keyword-pattern masker.
    #    The ReDoS budget is hand-synced across the pair as well: $TimeoutMs above, AppConfig.InputRegexTimeoutMs there.
    #
    # NOTE: src/Servy.CLI/Servy.psm1 (Format-SecureLogMessage) is a SEPARATE mechanism that
    # masks CLI option values (--password=…) and is kept in sync with the [Sensitive]
    # attribute on CLI option properties, not with this keyword list.

    # Entries are matched with '_' or '-' as a word boundary on both sides, so a broad keyword
    # (SECRET, TOKEN, PASSWORD, API) already covers PREFIX_KEYWORD and KEYWORD_SUFFIX
    # (e.g. CLIENT_SECRET, APP_SECRET, SECRET_KEY, DATABASE_PASSWORD, API_KEY, TELEGRAM_TOKEN, DISCORD_TOKEN).
    # Only add a compound entry when neither of its constituent parts is listed (e.g. PRIVATE_KEY, SSH_KEY),
    # or when it is also written without a separator (secretKey, authKey).

    # Long/unambiguous: a letter/digit prefix is allowed (e.g. DBPASSWORD, PGPASSWORD, APITOKEN, APIKEY, MY_PASSWORD)
    $looseKeys = @(
        # --- Core Credentials ---
        "PASSWORD", "PASSWD", "PASSCODE", "PASSPHRASE", "USERPWD",

        # --- Web & Mobile Auth (JWT/OAuth/Personal Tokens) ---
        "TOKEN", "CREDENTIAL",

        # --- Cloud & Infrastructure (AWS/Azure/GCP) ---
        "SECRET", "ACCOUNTKEY", "ACCESSKEY", "SIGNATURE",

        # --- Databases & Storage ---
        "CONNECTIONSTRING", "CONNSTR", "DATABASE_URL",
        "PROVIDER_CONNECTION_STRING",

        # --- Cryptography & Identity (Specific KEY variants) ---
        "PRIVATE_KEY", "SSH_KEY", "APIKEY", "ENCRYPTION_KEY", "SIGNING_KEY", "MASTER_KEY",
        "SECRET_KEY", "AUTH_KEY", "SESSION_KEY", "JWT_KEY", "SAS_KEY",
        "CERTIFICATE", "THUMBPRINT",

        # --- API & Integration Tokens ---
        "BROWSER_KEY", "WEBHOOK_URL",
        "KUBE_CONFIG"
    )

    # Short/ambiguous: keep strict leading boundary to avoid false positives (e.g., COMPAT, CONCERT, ARKANSAS)
    $strictKeys = @(
        # --- Short Core Credentials ---
        "PWD", "PASS", "PIN",

        # --- Web & Mobile Auth ---
        "AUTH", "AUTHORIZATION", "BEARER", "JWT", "SESSION", "COOKIE", "PAT",

        # --- Cloud & Infrastructure ---
        "SAS", "SIG", "SKEY", "TENANT_ID",

        # --- Databases & Storage ---
        "DSN",

        # --- Cryptography & Identity ---
        "CERT", "PFX", "PEM", "SALT", "PEPPER",

        # --- API Service Identifiers ---
        "API"
    )

    # A hyphen counts as an underscore (private-key), a listed separator is optional (privateKey), and the compounds
    # listed without a separator also match with one (api-key, connection_string). Parity: ToKeyPattern in ServiceHelper.cs.
    $toKeyPattern = {
        param($keyword)
        [regex]::Escape($keyword).Replace('_', '[_\-]?') -creplace '^(API|ACCESS|ACCOUNT|CONNECTION|CONN)(KEY|STRING|STR)$', '$1[_\-]?$2'
    }

    $loosePattern  = [string]::Join('|', ($looseKeys  | ForEach-Object { & $toKeyPattern $_ }))
    $strictPattern = [string]::Join('|', ($strictKeys | ForEach-Object { & $toKeyPattern $_ }))

    # A run of words joined by '_' or '-' is tried once, from its first word, and the key group holds the run up to its end.
    # Trying it again from every keyword inside it takes quadratic time (PASSWORD-PASSWORD-...).
    # The group is atomic: every keyword in the run leads to the same end, so giving anything back cannot help.
    # Parity: KeywordBoundaryPattern in ServiceHelper.cs.
    $keyBoundary = "(?i)(?<![a-zA-Z0-9])(?<![a-zA-Z0-9][_\-])(?<key>(?>(?:[A-Za-z0-9]+[_\-])*?(?:[A-Za-z0-9]*(?:$loosePattern)S?[0-9]*|(?:$strictPattern)S?)(?>(?:[_\-][A-Za-z0-9]+)*)(?![a-zA-Z0-9])))"

    # Constructed via concatenation to avoid multi-line here-string whitespace issues.
    # WARNING: keep in sync with the value constants and MaskingRegex in the parity twin (ServiceHelper.cs).
    # A value is either a complete quoted string, or every word up to the next command-flag
    # delimiter (-x / /x, or the same behind a quote), with any quotes inside those words.
    # To maintain security guarantees, any matched value is fully redacted as ********.
    # Suffix matching logic pulled inside the (?<key>...) group boundary to protect composite keys.
    # The choice blocks are wrapped in atomic groups (?>...) to eliminate catastrophic backtracking timeouts.
    $dq   = "(?>`"(?:\\[\s\S]?|[^`"\\])*(?:`"|\z))"   # Double quoted: \" is escaped, \\ is a backslash, a missing closing quote runs to the end of the text
    $sq   = "'[^']*'"                                 # Single quoted
    $end  = "(?=[\s,;}\]]|\z)"                        # A quoted value is complete only when nothing is glued to its closing quote
    # One word, with any quotes inside it. After its first character an apostrophe is a plain character, and a
    # double quote that ends the word closes an argument that was opened before the key ("--password=abc").
    $word = "(?>(?:$dq|$sq|[^\s`"])(?:`"$end|$dq|[^\s`"])*)"
    # Directly after another key inside the value ("token": "-abc", token "-abc"): what follows is the value of that key, not a flag
    $afterKey = "(?<=(?:$loosePattern|(?<![a-zA-Z0-9])(?:$strictPattern))[A-Za-z0-9_\-]*(?:(?:\\?[`"'])?\s*[:=]|(?=\s+[`"'])))"
    $regexPattern = $keyBoundary +
        # Separator: ':', '=' or '/' (':' and '=' also after the closing quote of a quoted key, " or \"), or whitespace before a non-flag
        "(?>(?<sep>(?:\\?[`"'])?\s*[:=]\s*|/)|(?<sep>\s+)(?![\-/]+[a-zA-Z]))" +
        "(?<val>(?>$dq$end|$sq$end|$word(?:(?:$afterKey\s+|\s+(?![`"']?[\-/]+[a-zA-Z]))$word)*))"

    $maskingRegex = New-Object System.Text.RegularExpressions.Regex (
        $regexPattern,
        [System.Text.RegularExpressions.RegexOptions]::None,
        [TimeSpan]::FromMilliseconds($TimeoutMs)
    )

    # The credentials of a URL (scheme://user:password@host), which no key name announces.
    # Runs after the key-based pass, which must see the original text to find where a value ends.
    # WARNING: keep in sync with UrlUserInfoRegex in the parity twin (ServiceHelper.cs).
    $urlUserInfoRegex = New-Object System.Text.RegularExpressions.Regex (
        '://[^\s/?#"]*@',
        [System.Text.RegularExpressions.RegexOptions]::None,
        [TimeSpan]::FromMilliseconds($TimeoutMs)
    )

    # Use MatchEvaluator to extract key and separator groups and redact the value completely
    $evaluator = [System.Text.RegularExpressions.MatchEvaluator] {
        param($m)

        $key = $m.Groups["key"].Value
        $sep = $m.Groups["sep"].Value

        return "$key$sep********"
    }

    try {
        $masked = $maskingRegex.Replace($Text, $evaluator)
        return $urlUserInfoRegex.Replace($masked, '://********@')
    } catch [System.Text.RegularExpressions.RegexMatchTimeoutException] {
        # Safety: a malformed/oversized payload triggered the ReDoS guard.
        # Fail closed: redact the whole payload rather than crash the caller.
        return '[MASKED DUE TO TIMEOUT]'
    }
}
