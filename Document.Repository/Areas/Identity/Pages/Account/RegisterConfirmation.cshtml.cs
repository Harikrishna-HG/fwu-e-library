using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc.RazorPages;

namespace Document.Repository.Areas.Identity.Pages.Account
{
    // Says the same thing for every address, so it cannot be used to find out who is
    // registered, and never shows the confirmation link itself.
    [AllowAnonymous]
    public class RegisterConfirmationModel : PageModel
    {
        public void OnGet()
        {
        }
    }
}
