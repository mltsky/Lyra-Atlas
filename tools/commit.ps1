# Commits the project to GitHub (https://github.com/mltsky/Lyra-Atlas) and pushes it.
#
#   tools\commit.ps1                         commit everything with "Lyra & Atlas <version>" and push
#   tools\commit.ps1 -Message "Fix the queue"   your own message
#   tools\commit.ps1 -Tag                     also tag the version (v2.38.0) and push the tag
#
# The first push opens Git Credential Manager's sign-in to GitHub (it comes with Git for Windows); after that it's remembered.
# Build output (bin, obj, artifacts) and MusicBee's API file stay out, as .gitignore says.

param(
    [string]$Message = "",
    [switch]$Tag,
    [string]$Remote = "https://github.com/mltsky/Lyra-Atlas.git",
    [string]$Branch = "main"
)

function Git {
    & git @args
    if ($LASTEXITCODE -ne 0) { throw "git $($args -join ' ') failed (exit $LASTEXITCODE)" }
}

try {
    if (-not (Get-Command git -ErrorAction SilentlyContinue)) {
        Write-Host "Git isn't installed. Get it from https://git-scm.com/download/win and run this again." -ForegroundColor Red
        exit 1
    }

    # the project's folder (this script is in its tools folder)
    $root = Split-Path -Parent $PSScriptRoot
    Set-Location $root

    # the version, from the app's project file
    $version = (Select-String -Path "app\HtpcPlayer.csproj" -Pattern "<Version>([^<]+)</Version>" | Select-Object -First 1).Matches.Groups[1].Value
    if (-not $version) { $version = "unknown" }
    Write-Host "Lyra & Atlas $version" -ForegroundColor Cyan

    if (-not (Test-Path ".git")) {
        Write-Host "No repository here yet: making one."
        Git init -b $Branch
    }

    # who the commits are by (asked once, kept for this repository)
    if (-not (git config user.name)) {
        $name = Read-Host "Your name for the commits"
        Git config user.name $name
    }
    if (-not (git config user.email)) {
        $email = Read-Host "Your e-mail for the commits (GitHub's no-reply address works)"
        Git config user.email $email
    }

    # the GitHub repository as "origin"
    $current = git remote get-url origin 2>$null
    if ($LASTEXITCODE -ne 0 -or -not $current) {
        Git remote add origin $Remote
    }
    elseif ($current -ne $Remote) {
        Write-Host "origin was ${current}: now $Remote"
        Git remote set-url origin $Remote
    }

    # on the branch to push
    $here = git rev-parse --abbrev-ref HEAD 2>$null
    if ($LASTEXITCODE -eq 0 -and $here -and $here -ne "HEAD" -and $here -ne $Branch) {
        Write-Host "On branch ${here}: switching to $Branch (made if it doesn't exist)."
        git show-ref --verify --quiet "refs/heads/$Branch"
        if ($LASTEXITCODE -eq 0) { Git checkout $Branch } else { Git checkout -b $Branch }
    }

    # everything changed, added or removed
    Git add -A
    git diff --cached --quiet
    if ($LASTEXITCODE -ne 0) {
        if (-not $Message) { $Message = "Lyra & Atlas $version" }
        Git commit -m $Message
    }
    else {
        Write-Host "Nothing new to commit: pushing what's there."
    }

    # what's on GitHub already (a README made with the repository, or commits from elsewhere) comes in first
    git fetch origin $Branch 2>$null
    if ($LASTEXITCODE -eq 0) {
        git merge-base --is-ancestor "origin/$Branch" HEAD
        if ($LASTEXITCODE -ne 0) {
            Write-Host "GitHub has commits this copy doesn't: bringing them in."
            git pull --no-rebase --allow-unrelated-histories --no-edit origin $Branch
            if ($LASTEXITCODE -ne 0) {
                Write-Host "They conflict with your changes. Fix the files git lists (git status), then run this again." -ForegroundColor Red
                exit 1
            }
        }
    }

    Git push -u origin $Branch

    if ($Tag) {
        $name = "v$version"
        git rev-parse -q --verify "refs/tags/$name" *> $null
        if ($LASTEXITCODE -eq 0) {
            Write-Host "Tag ${name} already exists: not made again."
        }
        else {
            Git tag -a $name -m "Lyra & Atlas $version"
        }
        Git push origin $name
    }

    Write-Host "Done: https://github.com/mltsky/Lyra-Atlas" -ForegroundColor Green
}
catch {
    Write-Host $_ -ForegroundColor Red
    exit 1
}
