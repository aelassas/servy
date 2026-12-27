#Requires -Version 5.1

# Dot-source the production script from the same directory securely
. (Join-Path $PSScriptRoot "ServySecurity.ps1")

# ---------------------------------------------------------------------
# TEST SUITE HARNESS
# ---------------------------------------------------------------------
Write-Host "====================================================" -ForegroundColor Cyan
Write-Host " Running ServySecurity.ps1 Tests               " -ForegroundColor Cyan
Write-Host "====================================================" -ForegroundColor Cyan
Write-Host ""

$testCases = @(
    # --- Empty / Whitespace Input Guards ---
    @{ Name = "Empty input passthrough"; Input = ""; Expected = "" },
    @{ Name = "Whitespace-only passthrough"; Input = "    "; Expected = "    " },

    # --- ReDoS Fail-Closed Timeout Redaction ---
    @{ Name = "ReDoS Fail-Closed Timeout Redaction"; Input = "PASSWORD=" + ("x" * 100000000); TimeoutMs = 1; Expected = "[MASKED DUE TO TIMEOUT]" },

    # --- The Composite Suffix Bug Fix Layer (Issue #3765) ---
    @{ Name = "Underscore Suffix: PASSWORD_HASH="; Input = "PASSWORD_HASH=hunter2"; Expected = "PASSWORD_HASH=********" },
    @{ Name = "Underscore Suffix: SECRET_DATA="; Input = "SECRET_DATA=sensitive_payload"; Expected = "SECRET_DATA=********" },
    @{ Name = "Underscore Suffix: PASSWORD_ENC:"; Input = "PASSWORD_ENC: encrypted_blob"; Expected = "PASSWORD_ENC: ********" },
    @{ Name = "Underscore Suffix: CLI Flag Suffix"; Input = "myapp.exe --password_hash secret_value"; Expected = "myapp.exe --password_hash ********" },

    # --- Pre-existing Prefix Structural Sanity Checks ---
    @{ Name = "Underscore Prefix: MY_PASSWORD="; Input = "MY_PASSWORD=hunter2"; Expected = "MY_PASSWORD=********" },
    @{ Name = "Underscore Prefix/Suffix Composite"; Input = "MY_PASSWORD_HASH=hunter2"; Expected = "MY_PASSWORD_HASH=********" },

    # --- Prefix Without Separator Tests (Issue #5877) ---
    @{ Name = "Prefix without separator: PGPASSWORD="; Input = "PGPASSWORD=abc"; Expected = "PGPASSWORD=********" },
    @{ Name = "Prefix without separator: DBPASSWORD="; Input = "DBPASSWORD=hunter2"; Expected = "DBPASSWORD=********" },
    @{ Name = "Prefix without separator: SMTPPASSWORD="; Input = "SMTPPASSWORD=s3cr3t"; Expected = "SMTPPASSWORD=********" },
    @{ Name = "Prefix without separator: APITOKEN="; Input = "APITOKEN=abc123"; Expected = "APITOKEN=********" },
    @{ Name = "Prefix without separator: GITHUBTOKEN="; Input = "GITHUBTOKEN=ghp_xxx"; Expected = "GITHUBTOKEN=********" },
    @{ Name = "Prefix without separator: AWSSECRET="; Input = "AWSSECRET=zz"; Expected = "AWSSECRET=********" },
    @{ Name = "Prefix without separator: --apikey"; Input = "myapp.exe --apikey KKK"; Expected = "myapp.exe --apikey ********" },

    # --- Plural Suffix Keyword Tests (Issue #6511) ---
    @{ Name = "Plural Suffix: AZURE_CREDENTIALS="; Input = "AZURE_CREDENTIALS=my_azure_secret_json"; Expected = "AZURE_CREDENTIALS=********" },
    @{ Name = "Plural Suffix: CREDENTIALS="; Input = "CREDENTIALS=sensitive_blob"; Expected = "CREDENTIALS=********" },
    @{ Name = "Plural Suffix: SECRETS="; Input = "SECRETS=top_secret_val"; Expected = "SECRETS=********" },
    @{ Name = "Plural Suffix: DOCKER_SECRETS="; Input = "DOCKER_SECRETS=token_val"; Expected = "DOCKER_SECRETS=********" },
    @{ Name = "Plural Suffix: TOKENS="; Input = "TOKENS=bearer_123"; Expected = "TOKENS=********" },
    @{ Name = "Plural Suffix: GITHUB_TOKENS="; Input = "GITHUB_TOKENS=ghp_abc"; Expected = "GITHUB_TOKENS=********" },
    @{ Name = "Plural Suffix: PASSWORDS="; Input = "PASSWORDS=secret123"; Expected = "PASSWORDS=********" },
    @{ Name = "Plural Suffix: CERTIFICATES="; Input = "CERTIFICATES=cert_data"; Expected = "CERTIFICATES=********" },
    @{ Name = "Plural Suffix: COOKIES="; Input = "COOKIES=session_cookie_val"; Expected = "COOKIES=********" },
    @{ Name = "Plural Suffix: CLI --secrets="; Input = "myapp.exe --secrets=secret_payload"; Expected = "myapp.exe --secrets=********" },
    @{ Name = "Plural composite: SECRETS_FILE="; Input = "SECRETS_FILE=/etc/x"; Expected = "SECRETS_FILE=********" },
    @{ Name = "Plural composite: TOKENS_PATH="; Input = "TOKENS_PATH=/x"; Expected = "TOKENS_PATH=********" },
    @{ Name = "Plural composite: DB_PASSWORDS_ENC="; Input = "DB_PASSWORDS_ENC=xx"; Expected = "DB_PASSWORDS_ENC=********" },

    # --- Keyword Followed By Digits (Issue #7623) ---
    @{ Name = "Digit Suffix: PASSWORD1="; Input = "PASSWORD1=hunter2"; Expected = "PASSWORD1=********" },
    @{ Name = "Digit Suffix: DB_PASSWORD2="; Input = "DB_PASSWORD2=hunter2"; Expected = "DB_PASSWORD2=********" },
    @{ Name = "Digit Suffix: SECRET2024="; Input = "SECRET2024=abc"; Expected = "SECRET2024=********" },
    @{ Name = "Digit Suffix: CLI --db-token2"; Input = "myapp.exe --db-token2 abc123"; Expected = "myapp.exe --db-token2 ********" },
    @{ Name = "Digit Suffix: TOKEN2="; Input = "TOKEN2=bearer_123"; Expected = "TOKEN2=********" },

    # --- Short-Key False Positive Guards (Issue #5877 Invariants) ---
    @{ Name = "Short-key false positive stays clean: COMPAT"; Input = "COMPAT=1"; Expected = "COMPAT=1" },
    @{ Name = "Short-key false positive stays clean: CONCERT"; Input = "CONCERT=tonight"; Expected = "CONCERT=tonight" },
    @{ Name = "Short-key false positive stays clean: ARKANSAS"; Input = "ARKANSAS=little_rock"; Expected = "ARKANSAS=little_rock" },
    @{ Name = "Short-key false positive stays clean: SECRETARY"; Input = "SECRETARY=john_doe"; Expected = "SECRETARY=john_doe" },
    @{ Name = "Short-key false positive stays clean: SECRETARY2"; Input = "SECRETARY2=john"; Expected = "SECRETARY2=john" },

    # --- Base Component Separator Branch Verifications ---
    @{ Name = "Branch A: Colon Separator"; Input = "API_KEY: my-secret-token"; Expected = "API_KEY: ********" },
    @{ Name = "Branch A: Forward Slash Separator"; Input = "API_KEY/my-secret-token"; Expected = "API_KEY/********" },
    @{ Name = "Branch B: Space Separator"; Input = "myapp.exe --password mysecret"; Expected = "myapp.exe --password ********" },

    # Standardized expectation to match the engine's targeted keyword redaction architecture
    @{ Name = "Branch B: Space Separator Multi-Word Value"; Input = "CONNSTR my server address password"; Expected = "CONNSTR ********" },

    # --- Quoted Values Preservation Constraints ---
    @{ Name = "Double Quoted Secret Value Mapping"; Input = 'PASSWORD="secret value with spaces"'; Expected = 'PASSWORD=********' },
    @{ Name = "Single Quoted Secret Value Mapping"; Input = "PASSWORD='secret value with spaces'"; Expected = "PASSWORD=********" },

    # --- Edge Boundaries & Non-Masking Invariant Safeguards ---
    @{ Name = "Flag Stop Lookahead Guard Invariant"; Input = "myapp.exe --password mysecret --verbose"; Expected = "myapp.exe --password ******** --verbose" },
    # --- Branch B (space separator): quoted values and the flag-stop lookahead ---
    # Arrange (the loop below is the Act and the Assert)
    @{ Name = "Branch B: Double Quoted Value"; Input = 'myapp.exe --password "my secret" --verbose'; Expected = 'myapp.exe --password ******** --verbose' },
    @{ Name = "Branch B: Single Quoted Value"; Input = "myapp.exe --password 'my secret' --verbose"; Expected = "myapp.exe --password ******** --verbose" },
    @{ Name = "Branch B: Dash Flag Is Not A Value"; Input = "myapp.exe --password --verbose"; Expected = "myapp.exe --password --verbose" },
    @{ Name = "Branch B: Slash Flag Is Not A Value"; Input = "myapp.exe --password /verbose"; Expected = "myapp.exe --password /verbose" },
    @{ Name = "Branch B: Multi-Word Stops At Slash Flag"; Input = "myapp.exe --password my secret /verbose"; Expected = "myapp.exe --password ******** /verbose" },

    # --- Branch A (explicit separator): a multi-word value stops at the next flag ---
    # Arrange (the loop below is the Act and the Assert)
    @{ Name = "Branch A: Multi-Word Stops At Dash Flag"; Input = "PASSWORD=my secret --verbose"; Expected = "PASSWORD=******** --verbose" },
    @{ Name = "Branch A: Multi-Word Stops At Slash Flag"; Input = "PASSWORD=my secret /verbose"; Expected = "PASSWORD=******** /verbose" },

    # --- A quote inside or around the value (Issue #8578) ---
    # Arrange (the loop below is the Act and the Assert)
    @{ Name = "Apostrophe inside an unquoted value"; Input = "PASSWORD=it's-secret"; Expected = 'PASSWORD=********' },
    @{ Name = "Quoted run inside an unquoted value"; Input = 'PASSWORD=ab"cd"ef'; Expected = 'PASSWORD=********' },
    @{ Name = "Unmatched opening quote"; Input = 'myapp.exe --password "abc def'; Expected = 'myapp.exe --password ********' },
    @{ Name = "Escaped quote inside a quoted value"; Input = 'myapp.exe --password "my\"secret" --verbose'; Expected = 'myapp.exe --password ******** --verbose' },
    @{ Name = "Escaped quote before a space in a quoted value"; Input = 'myapp.exe --password "my\" -secret" --verbose'; Expected = 'myapp.exe --password ******** --verbose' },
    @{ Name = "Quoted JSON key"; Input = '--config {"password":"hunter2","user":"bob"}'; Expected = '--config {"password":********,"user":"bob"}' },
    @{ Name = "Quoted JSON key with escaped quotes"; Input = '--config "{\"password\":\"hunter2\"}" --verbose'; Expected = '--config "{\"password\":******** --verbose' },
    @{ Name = "Quoted JSON value that looks like a flag"; Input = '{"pin": 1234, "password": "-abc"}'; Expected = '{"pin": ********' },
    @{ Name = "Second key whose value looks like a flag"; Input = "PASSWORD=it's, token= -abc"; Expected = 'PASSWORD=********' },

    # --- A quote inside the value does not swallow the next flag (Issue #8578) ---
    # Arrange (the loop below is the Act and the Assert)
    @{ Name = "Apostrophe does not pair with a later argument"; Input = "PASSWORD=it's-secret --user o'neil"; Expected = "PASSWORD=******** --user o'neil" },
    @{ Name = "Closing quote of the enclosing argument"; Input = '"--password=abc def" --name "x y"'; Expected = '"--password=******** --name "x y"' },
    @{ Name = "Escaped backslash before the closing quote"; Input = '--password "dir\\" --user "bob"'; Expected = '--password ******** --user "bob"' },
    @{ Name = "Quoted flag after the value"; Input = '"--password=abc" "--name=x y"'; Expected = '"--password=******** "--name=x y"' },

    # --- Keys written with hyphens, and compound keywords written with a separator (Issue #8581) ---
    # Arrange (the loop below is the Act and the Assert)
    @{ Name = "Hyphenated flag: --api-key"; Input = "myapp.exe --api-key abc123 --verbose"; Expected = "myapp.exe --api-key ******** --verbose" },
    @{ Name = "Hyphenated flag: --private-key="; Input = "myapp.exe --private-key=abc123"; Expected = "myapp.exe --private-key=********" },
    @{ Name = "Hyphenated suffix: --token-value"; Input = "myapp.exe --token-value abc123"; Expected = "myapp.exe --token-value ********" },
    @{ Name = "Hyphenated header: X-Api-Key"; Input = "X-Api-Key: abc123"; Expected = "X-Api-Key: ********" },
    @{ Name = "Hyphenated flag: --connection-string"; Input = 'myapp.exe --connection-string "Server=x;Pwd=y" --verbose'; Expected = 'myapp.exe --connection-string ******** --verbose' },
    @{ Name = "Hyphenated second key whose value looks like a flag"; Input = '{"pin": 1234, "token-value": "-abc"}'; Expected = '{"pin": ********' },
    @{ Name = "Underscored compound: AZURE_STORAGE_CONNECTION_STRING"; Input = "AZURE_STORAGE_CONNECTION_STRING=abc123"; Expected = "AZURE_STORAGE_CONNECTION_STRING=********" },
    @{ Name = "Underscored compound: ACCOUNT_KEY"; Input = "ACCOUNT_KEY=abc123"; Expected = "ACCOUNT_KEY=********" },
    @{ Name = "Hyphenated non-secret keys stay"; Input = "myapp.exe --foreign-key id --compat-mode on"; Expected = "myapp.exe --foreign-key id --compat-mode on" },
    @{ Name = "Long run of hyphenated keywords does not time out"; Input = "PASSWORD-" * 2500; Expected = "PASSWORD-" * 2500 },

    # --- A run of joined words is tried once, from its first word (Issue #8629) ---
    # Arrange (the loop below is the Act and the Assert)
    @{ Name = "Very long run of joined keywords: PASSWORD-"; Input = "PASSWORD-" * 30000; Expected = "PASSWORD-" * 30000 },
    @{ Name = "Very long run of joined keywords: api_"; Input = "api_" * 30000; Expected = "api_" * 30000 },
    @{ Name = "Very long run of joined keywords with a value"; Input = ("PASSWORD-" * 30000) + "FILE=abc123 --verbose"; Expected = ("PASSWORD-" * 30000) + "FILE=******** --verbose" },
    @{ Name = "Long run of joined words before a key"; Input = ("order-" * 5000) + "password=abc123 --verbose"; Expected = ("order-" * 5000) + "password=******** --verbose" },

    # --- Compound keywords written without a separator: camelCase, or one word (Issue #8586) ---
    # Arrange (the loop below is the Act and the Assert)
    @{ Name = "Unseparated flag: --privateKey"; Input = "myapp.exe --privateKey abc123 --verbose"; Expected = "myapp.exe --privateKey ******** --verbose" },
    @{ Name = "Unseparated JSON key: encryptionKey"; Input = '{"encryptionKey":"abc123","user":"bob"}'; Expected = '{"encryptionKey":********,"user":"bob"}' },
    @{ Name = "Unseparated name: MASTERKEY"; Input = "MASTERKEY=abc123"; Expected = "MASTERKEY=********" },
    @{ Name = "Unseparated name: SSHKEY"; Input = "SSHKEY=abc123"; Expected = "SSHKEY=********" },
    @{ Name = "Unseparated non-secret keys stay"; Input = "foreignKey=id primaryKey=id"; Expected = "foreignKey=id primaryKey=id" },

    # --- The signature of an Azure SAS URL, whose parameter is named sig (Issue #8587) ---
    # Arrange (the loop below is the Act and the Assert)
    @{ Name = "SAS URL: sig"; Input = "azcopy copy . https://acct.blob.core.windows.net/c?sv=2022-11-02&sp=rw&sig=AbC123%3D --recursive"; Expected = "azcopy copy . https://acct.blob.core.windows.net/c?sv=2022-11-02&sp=rw&sig=******** --recursive" },
    @{ Name = "Words containing sig stay"; Input = "--signal=TERM --design=flat"; Expected = "--signal=TERM --design=flat" },

    # --- secretKey, authKey, sessionKey, jwtKey and sasKey written without a separator (Issues #8588, #8589) ---
    # Arrange (the loop below is the Act and the Assert)
    @{ Name = "Unseparated flag: --secretKey"; Input = "myapp.exe --secretKey abc123 --verbose"; Expected = "myapp.exe --secretKey ******** --verbose" },
    @{ Name = "Unseparated JSON key: secretKey"; Input = '{"secretKey":"abc123","user":"bob"}'; Expected = '{"secretKey":********,"user":"bob"}' },
    @{ Name = "Unseparated name: TS_AUTHKEY"; Input = "TS_AUTHKEY=abc123"; Expected = "TS_AUTHKEY=********" },
    @{ Name = "Unseparated JSON key: sessionKey"; Input = '{"sessionKey":"abc123","user":"bob"}'; Expected = '{"sessionKey":********,"user":"bob"}' },
    @{ Name = "Unseparated flag: --jwtKey"; Input = "myapp.exe --jwtKey abc123 --verbose"; Expected = "myapp.exe --jwtKey ******** --verbose" },
    @{ Name = "Unseparated name: SASKEY"; Input = "SASKEY=abc123"; Expected = "SASKEY=********" },

    # --- Credentials inside a URL, which no key name announces (Issue #8583) ---
    # Arrange (the loop below is the Act and the Assert)
    @{ Name = "URL credentials after a flag"; Input = '--db postgres://bob:s3cr3t@db:5432/app --port 80'; Expected = '--db postgres://********@db:5432/app --port 80' },
    @{ Name = "URL credentials without a user name"; Input = 'REDIS_URL=redis://:s3cr3t@cache:6379/0'; Expected = 'REDIS_URL=redis://********@cache:6379/0' },
    @{ Name = "URL glued to a short flag"; Input = 'curl -xhttp://bob:s3cr3t@proxy:8080'; Expected = 'curl -xhttp://********@proxy:8080' },
    @{ Name = "Unescaped at sign in the URL password"; Input = '--proxy http://bob:p@ss@proxy:8080'; Expected = '--proxy http://********@proxy:8080' },
    @{ Name = "Apostrophe in the URL password"; Input = '--proxy http://bob:it''s@proxy:8080'; Expected = '--proxy http://********@proxy:8080' },
    @{ Name = "Several URLs in one value"; Input = '--hosts amqp://bob:s1@h1,amqp://eve:s2@h2'; Expected = '--hosts amqp://********@h1,amqp://********@h2' },
    @{ Name = "Several hosts in one URL"; Input = 'MONGO_URI=mongodb://bob:s3cr3t@m1:27017,m2:27017/app'; Expected = 'MONGO_URI=mongodb://********@m1:27017,m2:27017/app' },
    @{ Name = "Key value with an at sign inside a URL"; Input = '--db jdbc:sqlserver://db:1433;user=sa;password=p@ss'; Expected = '--db jdbc:sqlserver://db:1433;user=sa;password=********' },
    @{ Name = "Sensitive key keeps its whole value masked"; Input = 'DATABASE_URL=postgres://bob:s3cr3t@db/app'; Expected = 'DATABASE_URL=********' },
    @{ Name = "At sign in the path or the query of a URL stays"; Input = '--url https://host:80/a@b?x=c@d'; Expected = '--url https://host:80/a@b?x=c@d' },
    @{ Name = "JSON with a URL and a mail address stays"; Input = '{"url":"https://host:80","mail":"bob@example.com"}'; Expected = '{"url":"https://host:80","mail":"bob@example.com"}' },
    @{ Name = "Mail address stays"; Input = '--mail bob@example.com'; Expected = '--mail bob@example.com' },
    @{ Name = "Long run of URL starts does not time out"; Input = ("a://b:" * 15000) + "c@h"; Expected = ("a://b:" * 14999) + "a://********@h" },

    # --- Each part of the compound-keyword separator, and each character that ends a quoted value ---
    # Arrange (the loop below is the Act and the Assert)
    @{ Name = "Hyphenated flag: --access-key"; Input = "myapp.exe --access-key abc123"; Expected = "myapp.exe --access-key ********" },
    @{ Name = "Underscored compound: CONN_STR"; Input = "CONN_STR=abc123"; Expected = "CONN_STR=********" },
    @{ Name = "Prefixed underscored compound: MYAPI_KEY"; Input = "MYAPI_KEY=abc123"; Expected = "MYAPI_KEY=********" },
    @{ Name = "Quoted value before a closing brace"; Input = '{"password":"my secret"} started'; Expected = '{"password":********} started' },
    @{ Name = "Quoted value before a closing bracket"; Input = '[PASSWORD="my secret"] started'; Expected = '[PASSWORD=********] started' },
    @{ Name = "Quoted value before a semicolon"; Input = 'Server=db;Password="my secret";Encrypt=true'; Expected = 'Server=db;Password=********;Encrypt=true' },

    # --- Single quotes, a space before the separator, and the characters that end a URL host ---
    # Arrange (the loop below is the Act and the Assert)
    @{ Name = "Space before the separator"; Input = "PASSWORD = -abc123"; Expected = "PASSWORD = ********" },
    @{ Name = "Single-quoted key"; Input = "{'password':'hunter2','user':'bob'}"; Expected = "{'password':********,'user':'bob'}" },
    @{ Name = "Single-quoted second key whose value looks like a flag"; Input = "{'pin': 1234, 'token': '-abc'}"; Expected = "{'pin': ********" },
    @{ Name = "Second key, a space, and a double-quoted value that looks like a flag"; Input = "PASSWORD=it's, token `"-abc`""; Expected = "PASSWORD=********" },
    @{ Name = "Second key, a space, and a single-quoted value that looks like a flag"; Input = "PASSWORD=it's, token '-abc'"; Expected = "PASSWORD=********" },
    @{ Name = "Single-quoted flag after the value"; Input = "myapp.exe --password abc '--name=x y'"; Expected = "myapp.exe --password ******** '--name=x y'" },
    @{ Name = "At sign in a query directly after the host stays"; Input = "--url https://host?mail=bob:x@example.com"; Expected = "--url https://host?mail=bob:x@example.com" },
    @{ Name = "At sign in a fragment directly after the host stays"; Input = "--url https://host#a:b@c"; Expected = "--url https://host#a:b@c" },

    @{ Name = "False Positive Boundary Exemption"; Input = "PASSWORDLESS login attempt"; Expected = "PASSWORDLESS login attempt" }
)

# --- Keyword coverage sweep: every entry in $looseKeys and $strictKeys must redact ---
# The two lists are locals of Protect-SensitiveString, so dot-sourcing does not expose them.
# Parse them out of the production script text instead of keeping a hand-synced copy here:
# a keyword added to the engine is then swept the moment it exists, and a removed one still fails.
function Get-KeywordListFromScript {
    param(
        [Parameter(Mandatory = $true)][string]$Text,
        [Parameter(Mandatory = $true)][string]$VariableName
    )

    # The array is terminated by a ')' at the start of its own line. Anchor on that, NOT on
    # the first ')': the comments inside $looseKeys contain parentheses, so a [^)]* body would
    # silently capture only the first few keywords and the sweep would still pass.
    $pattern = '(?sm)\$' + [regex]::Escape($VariableName) + '\s*=\s*@\((?<body>.*?)^\s*\)'
    $match = [regex]::Match($Text, $pattern)
    if (-not $match.Success) {
        throw "Could not locate `$$VariableName in ServySecurity.ps1 - the sweep would silently test nothing."
    }

    # Drop comments before harvesting the quoted tokens.
    $body = [regex]::Replace($match.Groups['body'].Value, '#[^\r\n]*', '')
    $keys = @([regex]::Matches($body, '"(?<k>[^"]+)"') | ForEach-Object { $_.Groups['k'].Value })

    if ($keys.Count -eq 0) {
        throw "`$$VariableName parsed to an empty list - the sweep would silently test nothing."
    }

    return $keys
}

$securityScriptText = Get-Content -LiteralPath (Join-Path $PSScriptRoot "ServySecurity.ps1") -Raw
$engineLooseKeys  = Get-KeywordListFromScript -Text $securityScriptText -VariableName 'looseKeys'
$engineStrictKeys = Get-KeywordListFromScript -Text $securityScriptText -VariableName 'strictKeys'

# The loose/strict split is the whole design of the masker, so sweep the two lists apart:
# a bare keyword matches from either list and cannot tell which one it came from.
foreach ($k in $engineLooseKeys) {
    if ($engineStrictKeys -contains $k) { throw "Keyword '$k' appears in both `$looseKeys and `$strictKeys." }
}

# Classification cannot be derived from the engine: a keyword moved between the two lists moves
# the derived expectation with it and the sweep stays green. Pin the strict set here so that a
# move fails loudly in either direction. Adding a NEW strict keyword must update this list (that
# is a deliberate classification decision); adding a loose keyword needs nothing, it is swept
# straight from the engine.
$pinnedStrictKeys = @(
    "PWD", "PASS", "PIN", "AUTH", "AUTHORIZATION", "BEARER", "JWT", "SESSION", "COOKIE", "PAT",
    "SAS", "SIG", "SKEY", "TENANT_ID", "DSN", "CERT", "PFX", "PEM", "SALT", "PEPPER", "API"
)
$strictDrift = @(Compare-Object -ReferenceObject $pinnedStrictKeys -DifferenceObject $engineStrictKeys)
if ($strictDrift.Count -gt 0) {
    $detail = ($strictDrift | ForEach-Object { "$($_.InputObject) $($_.SideIndicator)" }) -join ', '
    throw "Strict keyword classification drift between ServySecurity.ps1 and the pinned list (<= pinned only, => engine only): $detail"
}

# The 'XX' prefix must not itself complete a loose keyword, or a strict prefixed case would
# redact for the wrong reason. Assert it rather than assume it.
foreach ($k in $engineStrictKeys) {
    foreach ($loose in $engineLooseKeys) {
        if ("XX$k" -like "*$loose*") { throw "Prefix probe 'XX$k' contains loose keyword '$loose' - pick another prefix." }
    }
}

# A loose keyword must redact bare AND behind a letter/digit prefix (PGPASSWORD, APITOKEN).
foreach ($k in $engineLooseKeys) {
    $testCases += @{ Name = "Loose keyword bare: $k"; Input = "$k=hunter2"; Expected = "$k=********" }
    $testCases += @{ Name = "Loose keyword prefixed: $k"; Input = "XX$k=hunter2"; Expected = "XX$k=********" }
}

# A strict keyword must redact bare but NOT behind a prefix - that boundary is what keeps
# COMPAT, CONCERT and ARKANSAS out of the masker.
foreach ($k in $engineStrictKeys) {
    $testCases += @{ Name = "Strict keyword bare: $k"; Input = "$k=hunter2"; Expected = "$k=********" }
    $testCases += @{ Name = "Strict keyword prefixed: $k"; Input = "XX$k=hunter2"; Expected = "XX$k=hunter2" }
}

# --- The default timeout: every production caller relies on it, every case above passes its own ---
# Arrange
$appConfigPath = Join-Path $PSScriptRoot "..\..\src\Servy.Core\Config\AppConfig.cs"
$timeoutMatch = [regex]::Match((Get-Content -LiteralPath $appConfigPath -Raw), 'const int InputRegexTimeoutMs = (?<ms>[0-9_]+);')
if (-not $timeoutMatch.Success) { throw "Could not read InputRegexTimeoutMs from AppConfig.cs." }
$expectedTimeout = [int]$timeoutMatch.Groups['ms'].Value.Replace('_', '')

# Act
$timeoutParameter = (Get-Command Protect-SensitiveString).ScriptBlock.Ast.Body.ParamBlock.Parameters |
    Where-Object { $_.Name.VariablePath.UserPath -eq 'TimeoutMs' }
$actualTimeout = $timeoutParameter.DefaultValue.SafeGetValue()

# Assert
if ($actualTimeout -ne $expectedTimeout) {
    throw "Protect-SensitiveString waits $actualTimeout ms by default, but AppConfig.InputRegexTimeoutMs is $expectedTimeout."
}

$passedCount = 0
$failedCount = 0

foreach ($case in $testCases) {
    $timeoutParam = if ($case.ContainsKey("TimeoutMs")) { $case.TimeoutMs } else { 2000 }
    $actual = Protect-SensitiveString -Text $case.Input -TimeoutMs $timeoutParam

    if ($actual -ceq $case.Expected) {
        Write-Host "[PASS] " -ForegroundColor Green -NoNewline
        Write-Host "$($case.Name)" -ForegroundColor Gray
        $passedCount++
    } else {
        Write-Host "[FAIL] " -ForegroundColor Red -NoNewline
        Write-Host "$($case.Name)" -ForegroundColor White -BackgroundColor Red
        Write-Host "       Input   : $($case.Input)" -ForegroundColor DarkGray
        Write-Host "       Expected: $($case.Expected)" -ForegroundColor Yellow
        Write-Host "       Actual  : $actual" -ForegroundColor Magenta
        $failedCount++
    }
}

Write-Host "----------------------------------------------------------" -ForegroundColor Cyan

if ($failedCount -eq 0) {
    Write-Host "ALL $passedCount TESTS PASSED SUCCESSFULLY!" -ForegroundColor Green
    Write-Host "==========================================================" -ForegroundColor Cyan
    exit 0
} else {
    Write-Host "SUITE COMPLETE: $passedCount Passed, $failedCount Failed." -ForegroundColor Red
    Write-Host "==========================================================" -ForegroundColor Cyan
    exit 1
}
