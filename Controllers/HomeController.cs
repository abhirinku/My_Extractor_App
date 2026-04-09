using Microsoft.AspNetCore.Mvc;
using ClosedXML.Excel;
using HtmlAgilityPack;
using Microsoft.Data.SqlClient;
using Microsoft.AspNetCore.Http;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Threading.Tasks;
// Added for Email
using System.Net;
using System.Net.Mail;

namespace ThreadChecker.Controllers
{
    public class HomeController : Controller
    {
        private static readonly HttpClient client = new HttpClient();
        private string connectionString = "Server=QWRLL3328\\MSSQLSERVER01;Database=ExtractorDB;Trusted_Connection=True;TrustServerCertificate=True;";

        // --- VIEW ACTIONS ---
        public IActionResult Index() => View();
        public IActionResult Signup() => View();
        public IActionResult Signin() => View();

        public IActionResult Welcome()
        {
            var userEmail = HttpContext.Session.GetString("UserEmail");
            if (string.IsNullOrEmpty(userEmail)) return RedirectToAction("Signin");
            return View();
        }

        // --- AUTHENTICATION LOGIC ---
        [HttpPost]
        public IActionResult Register(string name, string email, string password)
        {
            using (SqlConnection conn = new SqlConnection(connectionString))
            {
                string checkQuery = "SELECT COUNT(1) FROM Users WHERE Email = @Email";
                SqlCommand checkCmd = new SqlCommand(checkQuery, conn);
                checkCmd.Parameters.AddWithValue("@Email", email);
                conn.Open();
                if ((int)checkCmd.ExecuteScalar() > 0) return Json(new { success = false, message = "User already Exist" });

                string insertQuery = "INSERT INTO Users (FullName, Email, Password) VALUES (@Name, @Email, @Password)";
                SqlCommand insertCmd = new SqlCommand(insertQuery, conn);
                insertCmd.Parameters.AddWithValue("@Name", name);
                insertCmd.Parameters.AddWithValue("@Email", email);
                insertCmd.Parameters.AddWithValue("@Password", password);
                insertCmd.ExecuteNonQuery();
                return Json(new { success = true });
            }
        }

        [HttpPost]
public IActionResult UpdatePassword(string email, string newPassword)
{
    // Replace with your actual connection string
    string connectionString = "Server=QWRLL3328\\MSSQLSERVER01;Database=ExtractorDB;Trusted_Connection=True;TrustServerCertificate=True;"; 
    
    using (SqlConnection conn = new SqlConnection(connectionString))
    {
        // Check if user exists first
        string checkQuery = "SELECT COUNT(1) FROM Users WHERE Email = @Email";
        SqlCommand checkCmd = new SqlCommand(checkQuery, conn);
        checkCmd.Parameters.AddWithValue("@Email", email);
        conn.Open();

        if ((int)checkCmd.ExecuteScalar() == 0)
        {
            return Json(new { success = false, message = "User not found. Please signup" });
        }

        // Update the password in the table
        string updateQuery = "UPDATE Users SET Password = @Password WHERE Email = @Email";
        SqlCommand updateCmd = new SqlCommand(updateQuery, conn);
        updateCmd.Parameters.AddWithValue("@Email", email);
        updateCmd.Parameters.AddWithValue("@Password", newPassword);
        updateCmd.ExecuteNonQuery();

        return Json(new { success = true, message = "Password updated successfully!" });
    }
}

        [HttpPost]
        public IActionResult Login(string email, string password)
        {
            using (SqlConnection conn = new SqlConnection(connectionString))
            {
                string query = "SELECT FullName FROM Users WHERE Email = @Email AND Password = @Password";
                SqlCommand cmd = new SqlCommand(query, conn);
                cmd.Parameters.AddWithValue("@Email", email);
                cmd.Parameters.AddWithValue("@Password", password);
                conn.Open();
                var user = cmd.ExecuteScalar();
                if (user != null)
                {
                    HttpContext.Session.SetString("UserEmail", email);
                    return Json(new { success = true });
                }
                return Json(new { success = false, message = "Incorrect credentials" });
            }
        }

        // --- EXTRACTION LOGIC ---
        [HttpPost]
        public async Task<IActionResult> ProcessFile(IFormFile file)
        {
            var results = new List<object>();
            if (file == null || file.Length == 0) return BadRequest("File not uploaded");
            try
            {
                using (var stream = new MemoryStream())
                {
                    await file.CopyToAsync(stream);
                    using (var workbook = new XLWorkbook(stream))
                    {
                        var ws = workbook.Worksheet(1);
                        var rows = ws.RangeUsed().RowsUsed().Skip(1);
                        foreach (var row in rows)
                        {
                            string id = row.Cell(2).GetString().Trim();
                            string link = await GetLinkFromThread(id);
                            results.Add(new { id = id, link = link });
                        }
                    }
                }
                return Json(results);
            }
            catch (Exception ex) { return BadRequest("Error: " + ex.Message); }
        }

        [HttpGet]
        public async Task<IActionResult> GetSingleId(string id)
        {
            if (string.IsNullOrEmpty(id)) return BadRequest("Invalid ID");
            string link = await GetLinkFromThread(id);
            return Json(new List<object> { new { id = id, link = link } });
        }

        private async Task<string> GetLinkFromThread(string id)
        {
            string url = "https://community.fabric.microsoft.com/t5/user/viewprofilepage/user-id/" + id;
            try
            {
                if (!client.DefaultRequestHeaders.Contains("User-Agent"))
                    client.DefaultRequestHeaders.Add("User-Agent", "Mozilla/5.0 (Windows NT 10.0; Win64; x64) AppleWebKit/537.36 (KHTML, like Gecko) Chrome/120.0.0.0 Safari/537.36");

                var html = await client.GetStringAsync(url);
                var doc = new HtmlDocument();
                doc.LoadHtml(html);

                var personal = doc.DocumentNode.SelectSingleNode("//dt[contains(text(),'Personal web page')]/following-sibling::dd/a");
                if (personal != null)
                {
                    string link = personal.GetAttributeValue("href", "");
                    if (IsValidExternal(link)) return link;
                }

                var links = doc.DocumentNode.SelectNodes("//a[@href]");
                if (links != null)
                {
                    foreach (var node in links)
                    {
                        string href = node.GetAttributeValue("href", "").Trim();
                        if (IsValidExternal(href)) return href;
                    }
                }
                return "";
            }
            catch { return ""; }
        }

        private static bool IsValidExternal(string url)
        {
            if (string.IsNullOrEmpty(url)) return false;
            url = url.ToLower();
            if (!url.StartsWith("http")) return false;
            string[] blocks = { "microsoft.com", "fabric.microsoft.com", "aka.ms", "powerbi.microsoft.com", "learn.microsoft.com", "t5/user" };
            if (blocks.Any(b => url.Contains(b))) return false;
            return true;
        }

        // --- RATING & EXPORT ---
        [HttpPost]
        public IActionResult SubmitRating(int rating)
        {
            string email = HttpContext.Session.GetString("UserEmail") ?? "Unknown";
            using (SqlConnection conn = new SqlConnection(connectionString))
            {
                string query = "INSERT INTO UserRatings (Email, Rating) VALUES (@Email, @Rating)";
                SqlCommand cmd = new SqlCommand(query, conn);
                cmd.Parameters.AddWithValue("@Email", email);
                cmd.Parameters.AddWithValue("@Rating", rating);
                conn.Open();
                cmd.ExecuteNonQuery();
                return Json(new { success = true });
            }
        }

        [HttpPost]
        public IActionResult ExportFile([FromBody] List<ResultModel> data)
        {
            using (var wb = new XLWorkbook())
            {
                var ws = wb.Worksheets.Add("Results");
                ws.Cell(1, 1).Value = "ID"; ws.Cell(1, 2).Value = "Web Link";
                int row = 2;
                foreach (var item in data)
                {
                    ws.Cell(row, 1).Value = item.id;
                    ws.Cell(row, 2).Value = item.link;
                    row++;
                }
                using (var stream = new MemoryStream())
                {
                    wb.SaveAs(stream);
                    return File(stream.ToArray(), "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet", "Data_Export.xlsx");
                }
            }
        }

        // --- EMAIL LOGIC ADDITION ---
        [HttpPost]
        public IActionResult SendEmail([FromBody] EmailRequest request)
        {
            try
            {
                byte[] fileBytes;
                using (var wb = new XLWorkbook())
                {
                    var ws = wb.Worksheets.Add("Results");
                    ws.Cell(1, 1).Value = "ID"; ws.Cell(1, 2).Value = "Web Link";
                    int row = 2;
                    foreach (var item in request.data) { ws.Cell(row, 1).Value = item.id; ws.Cell(row, 2).Value = item.link; row++; }
                    using (var stream = new MemoryStream()) { wb.SaveAs(stream); fileBytes = stream.ToArray(); }
                }

                MailMessage mail = new MailMessage();
                mail.From = new MailAddress("abhirinku143007@gmail.com");
                mail.To.Add(request.email);
                mail.Subject = "Thread Extractor Results";
                mail.Body = "Please find the attached thread extraction report.";
                mail.Attachments.Add(new Attachment(new MemoryStream(fileBytes), "Results.xlsx"));

                SmtpClient smtp = new SmtpClient("smtp.gmail.com", 587);
                smtp.Credentials = new NetworkCredential("abhirinku143007@gmail.com", "vshpetbbaqooflfc");
                smtp.EnableSsl = true;
                smtp.Send(mail);

                return Json(new { success = true });
            }
            catch (Exception ex) { return Json(new { success = false, message = ex.Message }); }
        }
    }

    public class ResultModel { public string id { get; set; } public string link { get; set; } }
    public class EmailRequest { public string email { get; set; } public List<ResultModel> data { get; set; } }
}