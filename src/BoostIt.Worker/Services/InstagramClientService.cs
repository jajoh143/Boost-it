using OpenQA.Selenium;
using OpenQA.Selenium.Chrome;
using OpenQA.Selenium.Support.UI;
using Microsoft.Extensions.Options;
using BoostIt.Worker.Configuration;

namespace BoostIt.Worker.Services;

/// <summary>
/// Selenium-based Instagram client that performs follow, unfollow, like,
/// and discovery actions through browser automation.
/// </summary>
public class InstagramClientService : IDisposable
{
    private readonly InstagramSettings _settings;
    private readonly ILogger<InstagramClientService> _logger;
    private IWebDriver? _driver;
    private bool _isLoggedIn;
    private readonly string _profileDataDir;

    public InstagramClientService(
        IOptions<InstagramSettings> settings,
        ILogger<InstagramClientService> logger)
    {
        _settings = settings.Value;
        _logger = logger;
        _profileDataDir = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "BoostIt", "ChromeProfile");
        Directory.CreateDirectory(_profileDataDir);
    }

    /// <summary>
    /// Initializes the Chrome browser with stealth-like options.
    /// </summary>
    public void InitializeBrowser()
    {
        if (_driver != null) return;

        var options = new ChromeOptions();
        options.AddArgument($"--user-data-dir={_profileDataDir}");
        options.AddArgument("--disable-blink-features=AutomationControlled");
        options.AddArgument("--no-sandbox");
        options.AddArgument("--disable-dev-shm-usage");
        options.AddArgument("--window-size=1280,900");
        options.AddExcludedArgument("enable-automation");
        options.AddAdditionalOption("useAutomationExtension", false);

        // Run headless on servers; remove this line for desktop with visible browser
        // options.AddArgument("--headless=new");

        _driver = new ChromeDriver(options);
        _driver.Manage().Timeouts().ImplicitWait = TimeSpan.FromSeconds(10);

        // Suppress the navigator.webdriver flag
        ((IJavaScriptExecutor)_driver).ExecuteScript(
            "Object.defineProperty(navigator, 'webdriver', {get: () => undefined})");

        _logger.LogInformation("Chrome browser initialized with profile: {Dir}", _profileDataDir);
    }

    /// <summary>
    /// Logs in to Instagram. Reuses existing session cookies when possible.
    /// </summary>
    public async Task<bool> LoginAsync(CancellationToken ct = default)
    {
        if (_isLoggedIn) return true;

        InitializeBrowser();

        try
        {
            _driver!.Navigate().GoToUrl("https://www.instagram.com/");
            await Task.Delay(3000, ct);

            // Check if already logged in via saved cookies/session
            if (IsLoggedIn())
            {
                _logger.LogInformation("Resumed existing Instagram session");
                _isLoggedIn = true;
                return true;
            }

            // Fill login form
            var usernameField = WaitForElement(By.CssSelector("input[name='username']"), 10);
            var passwordField = WaitForElement(By.CssSelector("input[name='password']"), 5);

            if (usernameField == null || passwordField == null)
            {
                _logger.LogError("Could not find login form elements");
                return false;
            }

            usernameField.Clear();
            await TypeLikeHuman(usernameField, _settings.Username, ct);
            await Task.Delay(500, ct);

            passwordField.Clear();
            await TypeLikeHuman(passwordField, _settings.Password, ct);
            await Task.Delay(1000, ct);

            passwordField.SendKeys(Keys.Enter);
            await Task.Delay(5000, ct);

            // Handle "Save Login Info" dialog if it appears
            DismissDialog("Not Now");
            await Task.Delay(2000, ct);

            // Handle notifications dialog
            DismissDialog("Not Now");
            await Task.Delay(1000, ct);

            if (IsLoggedIn())
            {
                _logger.LogInformation("Successfully logged in as {Username}", _settings.Username);
                _isLoggedIn = true;
                return true;
            }

            _logger.LogError("Login failed - could not verify session");
            return false;
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Login failed with exception");
            return false;
        }
    }

    /// <summary>
    /// Follows a user by navigating to their profile and clicking Follow.
    /// </summary>
    public async Task<bool> FollowUserAsync(string username, CancellationToken ct = default)
    {
        try
        {
            _driver!.Navigate().GoToUrl($"https://www.instagram.com/{username}/");
            await Task.Delay(2000, ct);

            var followBtn = FindFollowButton();
            if (followBtn == null)
            {
                _logger.LogWarning("No follow button found for @{Username} (may already follow)", username);
                return false;
            }

            var btnText = followBtn.Text.Trim().ToLower();
            if (btnText is "following" or "requested")
            {
                _logger.LogDebug("Already following @{Username}", username);
                return false;
            }

            followBtn.Click();
            await Task.Delay(1500, ct);

            _logger.LogInformation("Followed @{Username}", username);
            return true;
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Failed to follow @{Username}", username);
            return false;
        }
    }

    /// <summary>
    /// Unfollows a user by navigating to their profile and clicking Following > Unfollow.
    /// </summary>
    public async Task<bool> UnfollowUserAsync(string username, CancellationToken ct = default)
    {
        try
        {
            _driver!.Navigate().GoToUrl($"https://www.instagram.com/{username}/");
            await Task.Delay(2000, ct);

            var followingBtn = FindButtonByText("Following");
            if (followingBtn == null)
            {
                _logger.LogWarning("Not currently following @{Username}", username);
                return false;
            }

            followingBtn.Click();
            await Task.Delay(1000, ct);

            // Confirm unfollow in the dialog
            var unfollowBtn = FindButtonByText("Unfollow");
            if (unfollowBtn == null)
            {
                _logger.LogWarning("Unfollow confirmation dialog not found for @{Username}", username);
                return false;
            }

            unfollowBtn.Click();
            await Task.Delay(1500, ct);

            _logger.LogInformation("Unfollowed @{Username}", username);
            return true;
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Failed to unfollow @{Username}", username);
            return false;
        }
    }

    /// <summary>
    /// Likes the N most recent posts on a user's profile.
    /// </summary>
    public async Task<int> LikeRecentPostsAsync(string username, int count = 3, CancellationToken ct = default)
    {
        try
        {
            _driver!.Navigate().GoToUrl($"https://www.instagram.com/{username}/");
            await Task.Delay(2000, ct);

            // Get post links
            var postLinks = _driver.FindElements(By.CssSelector("article a[href*='/p/']"))
                .Take(count)
                .Select(a => a.GetAttribute("href"))
                .Where(h => h != null)
                .ToList();

            if (postLinks.Count == 0)
            {
                _logger.LogDebug("No posts found for @{Username}", username);
                return 0;
            }

            int liked = 0;
            foreach (var link in postLinks)
            {
                if (ct.IsCancellationRequested) break;

                _driver!.Navigate().GoToUrl(link!);
                await Task.Delay(2000, ct);

                // Find the like button (heart icon that's not already liked)
                var likeBtn = FindLikeButton();
                if (likeBtn != null)
                {
                    likeBtn.Click();
                    liked++;
                    _logger.LogDebug("Liked post {Link}", link);
                    await Task.Delay(1500, ct);
                }
            }

            _logger.LogInformation("Liked {Count} posts for @{Username}", liked, username);
            return liked;
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Failed to like posts for @{Username}", username);
            return 0;
        }
    }

    /// <summary>
    /// Discovers accounts from a hashtag page.
    /// Returns list of (username, bio) tuples.
    /// </summary>
    public async Task<List<DiscoveredAccount>> DiscoverFromHashtagAsync(
        string hashtag, int maxAccounts = 20, CancellationToken ct = default)
    {
        var discovered = new List<DiscoveredAccount>();
        var tag = hashtag.TrimStart('#');

        try
        {
            _driver!.Navigate().GoToUrl($"https://www.instagram.com/explore/tags/{tag}/");
            await Task.Delay(3000, ct);

            // Collect post links from the hashtag page
            var postLinks = _driver.FindElements(By.CssSelector("article a[href*='/p/']"))
                .Take(maxAccounts)
                .Select(a => a.GetAttribute("href"))
                .Where(h => !string.IsNullOrEmpty(h))
                .Distinct()
                .ToList();

            foreach (var link in postLinks)
            {
                if (ct.IsCancellationRequested) break;

                _driver!.Navigate().GoToUrl(link!);
                await Task.Delay(2000, ct);

                var usernameEl = _driver.FindElements(
                    By.CssSelector("header a.notranslate, header a[href*='/']")).FirstOrDefault();

                if (usernameEl == null) continue;

                var username = usernameEl.Text.Trim();
                if (string.IsNullOrEmpty(username)) continue;

                // Navigate to profile to get bio
                _driver.Navigate().GoToUrl($"https://www.instagram.com/{username}/");
                await Task.Delay(1500, ct);

                var bio = GetBioText();
                var fullName = GetFullNameText();

                discovered.Add(new DiscoveredAccount
                {
                    Username = username,
                    Bio = bio,
                    FullName = fullName
                });

                _logger.LogDebug("Discovered @{Username} from #{Hashtag}", username, tag);
            }
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Error discovering from #{Hashtag}", tag);
        }

        _logger.LogInformation("Discovered {Count} accounts from #{Hashtag}", discovered.Count, tag);
        return discovered;
    }

    /// <summary>
    /// Discovers accounts by scanning followers of a seed account.
    /// </summary>
    public async Task<List<DiscoveredAccount>> DiscoverFromFollowersAsync(
        string seedAccount, int maxAccounts = 15, CancellationToken ct = default)
    {
        var discovered = new List<DiscoveredAccount>();

        try
        {
            _driver!.Navigate().GoToUrl($"https://www.instagram.com/{seedAccount}/");
            await Task.Delay(2000, ct);

            // Click on followers link
            var followersLink = _driver.FindElements(By.CssSelector("a[href*='/followers/']")).FirstOrDefault();
            if (followersLink == null)
            {
                _logger.LogWarning("Could not find followers link for @{Account}", seedAccount);
                return discovered;
            }

            followersLink.Click();
            await Task.Delay(3000, ct);

            // Scroll the followers dialog to load more
            var dialog = _driver.FindElements(By.CssSelector("div[role='dialog']")).FirstOrDefault();
            if (dialog == null) return discovered;

            var userLinks = dialog.FindElements(By.CssSelector("a[href*='/']"))
                .Select(a => a.GetAttribute("href"))
                .Where(h => !string.IsNullOrEmpty(h) && h.Count(c => c == '/') == 4)
                .Distinct()
                .Take(maxAccounts)
                .ToList();

            // Close dialog
            var closeBtn = _driver.FindElements(By.CssSelector("button[aria-label='Close']")).FirstOrDefault();
            closeBtn?.Click();
            await Task.Delay(1000, ct);

            foreach (var profileUrl in userLinks)
            {
                if (ct.IsCancellationRequested) break;

                _driver!.Navigate().GoToUrl(profileUrl!);
                await Task.Delay(1500, ct);

                var username = profileUrl!.Split('/').Where(s => !string.IsNullOrEmpty(s)).LastOrDefault();
                if (string.IsNullOrEmpty(username)) continue;

                var bio = GetBioText();
                var fullName = GetFullNameText();

                discovered.Add(new DiscoveredAccount
                {
                    Username = username,
                    Bio = bio,
                    FullName = fullName
                });
            }
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Error discovering from @{Account} followers", seedAccount);
        }

        return discovered;
    }

    /// <summary>
    /// Checks if a specific user follows you back.
    /// </summary>
    public async Task<bool> DoesUserFollowBackAsync(string username, CancellationToken ct = default)
    {
        try
        {
            _driver!.Navigate().GoToUrl($"https://www.instagram.com/{username}/");
            await Task.Delay(2000, ct);

            // Look for "Follows you" text on their profile
            var pageSource = _driver.PageSource;
            return pageSource.Contains("Follows you", StringComparison.OrdinalIgnoreCase);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Error checking follow-back for @{Username}", username);
            return false;
        }
    }

    #region Private Helpers

    private bool IsLoggedIn()
    {
        try
        {
            var navElements = _driver!.FindElements(By.CssSelector("nav a[href*='/direct/']"));
            return navElements.Count > 0 || _driver.Url.Contains("/accounts/onetap");
        }
        catch
        {
            return false;
        }
    }

    private async Task TypeLikeHuman(IWebElement element, string text, CancellationToken ct)
    {
        var random = new Random();
        foreach (var c in text)
        {
            element.SendKeys(c.ToString());
            await Task.Delay(random.Next(50, 200), ct);
        }
    }

    private void DismissDialog(string buttonText)
    {
        try
        {
            var buttons = _driver!.FindElements(By.TagName("button"));
            var btn = buttons.FirstOrDefault(b =>
                b.Text.Trim().Equals(buttonText, StringComparison.OrdinalIgnoreCase));
            btn?.Click();
        }
        catch { /* Dialog might not appear */ }
    }

    private IWebElement? WaitForElement(By by, int timeoutSeconds)
    {
        try
        {
            var wait = new WebDriverWait(_driver!, TimeSpan.FromSeconds(timeoutSeconds));
            return wait.Until(d => d.FindElement(by));
        }
        catch
        {
            return null;
        }
    }

    private IWebElement? FindFollowButton()
    {
        try
        {
            var buttons = _driver!.FindElements(By.TagName("button"));
            return buttons.FirstOrDefault(b =>
            {
                var text = b.Text.Trim().ToLower();
                return text is "follow" or "following" or "requested";
            });
        }
        catch { return null; }
    }

    private IWebElement? FindButtonByText(string text)
    {
        try
        {
            var buttons = _driver!.FindElements(By.TagName("button"));
            return buttons.FirstOrDefault(b =>
                b.Text.Trim().Equals(text, StringComparison.OrdinalIgnoreCase));
        }
        catch { return null; }
    }

    private IWebElement? FindLikeButton()
    {
        try
        {
            // Look for the heart SVG button that's not already filled (liked)
            var svgButtons = _driver!.FindElements(
                By.CssSelector("section button svg[aria-label='Like']"));
            return svgButtons.FirstOrDefault()?.FindElement(By.XPath("./ancestor::button"));
        }
        catch { return null; }
    }

    private string? GetBioText()
    {
        try
        {
            var bioElement = _driver!.FindElements(By.CssSelector("div.-vDIg span, header section > div > span"))
                .FirstOrDefault();
            return bioElement?.Text;
        }
        catch { return null; }
    }

    private string? GetFullNameText()
    {
        try
        {
            var nameElement = _driver!.FindElements(By.CssSelector("header section h1, header section h2"))
                .FirstOrDefault();
            return nameElement?.Text;
        }
        catch { return null; }
    }

    #endregion

    public void Dispose()
    {
        _driver?.Quit();
        _driver?.Dispose();
        _driver = null;
        _isLoggedIn = false;
    }
}

public class DiscoveredAccount
{
    public string Username { get; set; } = string.Empty;
    public string? Bio { get; set; }
    public string? FullName { get; set; }
}
