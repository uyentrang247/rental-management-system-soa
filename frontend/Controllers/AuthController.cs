using System;
using System.Collections.Generic;
using System.Net.Http.Json;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using RentalManagement.Frontend.Models;
using RentalManagement.Frontend.Services;

namespace RentalManagement.Frontend.Controllers;

public class AuthController : Controller
{
    private readonly BackendApiClient _apiClient;

    public AuthController(BackendApiClient apiClient)
    {
        _apiClient = apiClient;
    }

    [HttpGet]
    public IActionResult Login()
    {
        var role = HttpContext.Session.GetString("Role");
        if (!string.IsNullOrEmpty(HttpContext.Session.GetString("AccessToken")))
        {
            return role == "TENANT"
                ? RedirectToAction("TenantHome", "Dashboard")
                : RedirectToAction("Index", "Dashboard");
        }
        return View(new LoginViewModel());
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Login(LoginViewModel model)
    {
        if (!ModelState.IsValid)
        {
            return View(model);
        }

        try
        {
            var response = await _apiClient.PostAsync("/api/auth/login", model);
            var apiResult = await response.Content.ReadFromJsonAsync<ApiResponse<AuthResponseViewModel>>();

            if (response.IsSuccessStatusCode && apiResult?.Success == true && apiResult.Data != null)
            {
                if (apiResult.Data.RequiresOtp)
                {
                    if (string.IsNullOrWhiteSpace(apiResult.Data.ChallengeId))
                    {
                        ViewBag.ErrorMessage = "Không tạo được phiên xác thực. Vui lòng thử lại.";
                        return View(model);
                    }
                    HttpContext.Session.SetString("LoginOtpChallengeId", apiResult.Data.ChallengeId);
                    return RedirectToAction(nameof(VerifyOtp));
                }
                HttpContext.Session.Remove("LoginOtpChallengeId");
                HttpContext.Session.SetString("AccessToken", apiResult.Data.AccessToken);
                HttpContext.Session.SetString("Username", apiResult.Data.User.Username);
                HttpContext.Session.SetString("FullName", apiResult.Data.User.FullName);
                HttpContext.Session.SetString("Role", apiResult.Data.User.Role);

                TempData["LoginSuccessMessage"] = string.IsNullOrWhiteSpace(apiResult.Message)
                    ? "Đăng nhập thành công."
                    : apiResult.Message;

                if (apiResult.Data.User.Role == "TENANT")
                {
                    return RedirectToAction("TenantHome", "Dashboard");
                }
                return RedirectToAction("Index", "Dashboard");
            }

            ViewBag.ErrorMessage = apiResult?.Message ?? "Đăng nhập không thành công.";
        }
        catch (Exception)
        {
            ViewBag.ErrorMessage = "Không thể kết nối đến máy chủ Backend API (:5000).";
        }

        return View(model);
    }

    [HttpGet]
    public IActionResult VerifyOtp()
    {
        if (string.IsNullOrEmpty(HttpContext.Session.GetString("LoginOtpChallengeId")))
            return RedirectToAction(nameof(Login));
        return View(new LoginOtpViewModel());
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> VerifyOtp(LoginOtpViewModel model)
    {
        var challengeId = HttpContext.Session.GetString("LoginOtpChallengeId");
        if (string.IsNullOrEmpty(challengeId)) return RedirectToAction(nameof(Login));
        if (!ModelState.IsValid) return View(model);
        try
        {
            var response = await _apiClient.PostAsync("/api/auth/verify-login-otp", new { challengeId, model.Code });
            var result = await response.Content.ReadFromJsonAsync<ApiResponse<AuthResponseViewModel>>();
            if (response.IsSuccessStatusCode && result?.Success == true && result.Data != null && !string.IsNullOrEmpty(result.Data.AccessToken))
            {
                HttpContext.Session.Remove("LoginOtpChallengeId");
                HttpContext.Session.SetString("AccessToken", result.Data.AccessToken);
                HttpContext.Session.SetString("Username", result.Data.User.Username);
                HttpContext.Session.SetString("FullName", result.Data.User.FullName);
                HttpContext.Session.SetString("Role", result.Data.User.Role);
                TempData["LoginSuccessMessage"] = "Đăng nhập thành công.";
                return result.Data.User.Role == "TENANT"
                    ? RedirectToAction("TenantHome", "Dashboard")
                    : RedirectToAction("Index", "Dashboard");
            }
            ModelState.AddModelError(nameof(model.Code), result?.Message ?? "Mã không hợp lệ hoặc đã hết hạn.");
        }
        catch (Exception)
        {
            ModelState.AddModelError(string.Empty, "Không thể kết nối đến dịch vụ xác thực.");
        }
        return View(model);
    }

    [HttpGet]
    public IActionResult ForgotPassword() => View(new ForgotPasswordViewModel());

    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> ForgotPassword(ForgotPasswordViewModel model)
    {
        if (!ModelState.IsValid) return View(model);
        try
        {
            var response = await _apiClient.PostAsync("/api/auth/forgot-password", model);
            if (response.StatusCode == System.Net.HttpStatusCode.TooManyRequests)
            {
                ModelState.AddModelError(string.Empty, "Bạn đã yêu cầu quá nhiều lần. Vui lòng thử lại sau ít phút.");
                return View(model);
            }
            if (!response.IsSuccessStatusCode)
            {
                ModelState.AddModelError(string.Empty, "Chưa thể xử lý yêu cầu. Vui lòng thử lại sau.");
                return View(model);
            }
            TempData["SuccessMessage"] = "Nếu email thuộc một tài khoản, mã đặt lại mật khẩu sẽ được gửi đến hộp thư đó.";
            return RedirectToAction(nameof(ResetPassword));
        }
        catch (Exception)
        {
            ModelState.AddModelError(string.Empty, "Không thể kết nối đến dịch vụ xác thực.");
            return View(model);
        }
    }

    [HttpGet]
    public IActionResult ResetPassword() => View(new ResetPasswordViewModel());

    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> ResetPassword(ResetPasswordViewModel model)
    {
        if (!ModelState.IsValid) return View(model);
        try
        {
            var response = await _apiClient.PostAsync("/api/auth/reset-password", new { model.Email, model.Code, model.NewPassword });
            var result = await response.Content.ReadFromJsonAsync<ApiResponse<bool>>();
            if (response.IsSuccessStatusCode && result?.Success == true)
            {
                HttpContext.Session.Clear();
                TempData["SuccessMessage"] = "Đã đặt lại mật khẩu. Vui lòng đăng nhập.";
                return RedirectToAction(nameof(Login));
            }
            ModelState.AddModelError(nameof(model.Code), result?.Message ?? "Mã không hợp lệ hoặc đã hết hạn.");
        }
        catch (Exception)
        {
            ModelState.AddModelError(string.Empty, "Không thể kết nối đến dịch vụ xác thực.");
        }
        return View(model);
    }

    [HttpGet]
    public IActionResult Register()
    {
        var role = HttpContext.Session.GetString("Role");
        if (string.IsNullOrEmpty(role)) return RedirectToAction(nameof(Login));
        if (role != "ADMIN" && role != "LANDLORD") return RedirectToAction(nameof(AccessDenied));

        return View(new RegisterViewModel { Role = "TENANT" });
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Register(RegisterViewModel model)
    {
        var role = HttpContext.Session.GetString("Role");
        if (string.IsNullOrEmpty(role)) return RedirectToAction(nameof(Login));
        if (role != "ADMIN" && role != "LANDLORD") return RedirectToAction(nameof(AccessDenied));

        if (role != "ADMIN")
        {
            model.Role = "TENANT";
        }

        if (!ModelState.IsValid)
        {
            return View(model);
        }

        try
        {
            var response = await _apiClient.PostAsync("/api/auth/register", model);
            var apiResult = await response.Content.ReadFromJsonAsync<ApiResponse<UserViewModel>>();

            if (response.IsSuccessStatusCode && apiResult?.Success == true)
            {
                TempData["SuccessMessage"] = apiResult.Message ?? "Cấp tài khoản mới thành công.";
                return RedirectToAction(nameof(Users));
            }

            ViewBag.ErrorMessage = apiResult?.Message ?? "Cấp tài khoản không thành công.";
        }
        catch (Exception)
        {
            ViewBag.ErrorMessage = "Không thể kết nối đến máy chủ Backend API (:5000).";
        }

        return View(model);
    }

    [HttpGet]
    public IActionResult Logout()
    {
        HttpContext.Session.Clear();
        return RedirectToAction("Index", "Dashboard");
    }

    [HttpGet]
    public async Task<IActionResult> Profile()
    {
        if (string.IsNullOrEmpty(HttpContext.Session.GetString("AccessToken")))
        {
            return RedirectToAction(nameof(Login));
        }

        UserViewModel? user = null;
        try
        {
            var response = await _apiClient.GetAsync("/api/auth/me");
            if (response.IsSuccessStatusCode)
            {
                var apiResult = await response.Content.ReadFromJsonAsync<ApiResponse<UserViewModel>>();
                user = apiResult?.Data;
            }
        }
        catch (Exception)
        {
            ViewBag.ErrorMessage = "Không thể tải thông tin cá nhân từ Backend API.";
        }

        ViewBag.UserInfo = user;
        return View(new ChangePasswordViewModel());
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> ChangePassword(ChangePasswordViewModel model)
    {
        if (string.IsNullOrEmpty(HttpContext.Session.GetString("AccessToken")))
        {
            return RedirectToAction(nameof(Login));
        }

        if (!ModelState.IsValid)
        {
            var meResp = await _apiClient.GetAsync("/api/auth/me");
            if (meResp.IsSuccessStatusCode)
            {
                var meResult = await meResp.Content.ReadFromJsonAsync<ApiResponse<UserViewModel>>();
                ViewBag.UserInfo = meResult?.Data;
            }
            return View("Profile", model);
        }

        try
        {
            var response = await _apiClient.PostAsync("/api/auth/change-password", new
            {
                model.CurrentPassword,
                model.NewPassword
            });
            var apiResult = await response.Content.ReadFromJsonAsync<ApiResponse<bool>>();

            if (response.IsSuccessStatusCode && apiResult?.Success == true)
            {
                HttpContext.Session.Clear();
                TempData["SuccessMessage"] = "Đã đổi mật khẩu. Vui lòng đăng nhập lại.";
                return RedirectToAction(nameof(Login));
            }

            TempData["ErrorMessage"] = apiResult?.Message ?? "Đổi mật khẩu thất bại.";
        }
        catch (Exception)
        {
            TempData["ErrorMessage"] = "Lỗi kết nối Backend API.";
        }

        return RedirectToAction(nameof(Profile));
    }

    [HttpGet]
    public async Task<IActionResult> Users()
    {
        var role = HttpContext.Session.GetString("Role");
        if (string.IsNullOrEmpty(role)) return RedirectToAction(nameof(Login));
        if (role != "ADMIN" && role != "LANDLORD") return RedirectToAction(nameof(AccessDenied));

        try
        {
            var response = await _apiClient.GetAsync("/api/auth/users");
            if (!response.IsSuccessStatusCode)
            {
                ViewBag.ErrorMessage = "Không có quyền truy cập hoặc phiên đăng nhập hết hạn.";
                return View(new List<UserViewModel>());
            }

            var apiResult = await response.Content.ReadFromJsonAsync<ApiResponse<List<UserViewModel>>>();

            var emailResp = await _apiClient.GetAsync("/api/auth/email-logs");
            if (emailResp.IsSuccessStatusCode)
            {
                var emailResult = await emailResp.Content.ReadFromJsonAsync<ApiResponse<List<EmailLogViewModel>>>();
                ViewBag.EmailLogs = emailResult?.Data ?? new List<EmailLogViewModel>();
            }

            return View(apiResult?.Data ?? new List<UserViewModel>());
        }
        catch (Exception)
        {
            ViewBag.ErrorMessage = "Không thể kết nối đến Backend API.";
            return View(new List<UserViewModel>());
        }
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> ToggleStatus(long id, bool isActive)
    {
        var role = HttpContext.Session.GetString("Role");
        if (string.IsNullOrEmpty(role)) return RedirectToAction(nameof(Login));
        if (role != "ADMIN" && role != "LANDLORD") return RedirectToAction(nameof(AccessDenied));

        try
        {
            var response = await _apiClient.PatchAsync($"/api/auth/users/{id}/status", new { IsActive = isActive });
            var apiResult = await response.Content.ReadFromJsonAsync<ApiResponse<UserViewModel>>();
            if (response.IsSuccessStatusCode && apiResult?.Success == true)
            {
                TempData["SuccessMessage"] = apiResult.Message ?? "Cập nhật trạng thái thành công.";
            }
            else
            {
                TempData["ErrorMessage"] = apiResult?.Message ?? "Không thể cập nhật trạng thái tài khoản.";
            }
        }
        catch (Exception)
        {
            TempData["ErrorMessage"] = "Lỗi khi cập nhật trạng thái tài khoản.";
        }

        return RedirectToAction(nameof(Users));
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> DeleteUser(long id)
    {
        if (HttpContext.Session.GetString("Role") != "ADMIN") return RedirectToAction(nameof(AccessDenied));
        try
        {
            using var response = await _apiClient.DeleteAsync($"/api/auth/users/{id}");
            var result = await response.Content.ReadFromJsonAsync<ApiResponse<bool>>();
            TempData[response.IsSuccessStatusCode && result?.Success == true ? "SuccessMessage" : "ErrorMessage"] =
                result?.Message ?? "Không thể xóa tài khoản.";
        }
        catch (Exception)
        {
            TempData["ErrorMessage"] = "Không thể kết nối dịch vụ tài khoản.";
        }
        return RedirectToAction(nameof(Users));
    }

    [HttpGet]
    public IActionResult AccessDenied()
    {
        return View();
    }
}
