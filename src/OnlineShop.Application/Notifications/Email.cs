namespace OnlineShop.Application.Notifications;

/// <param name="Headers">Extra headers such as <c>List-Unsubscribe</c> (RFC 8058) for messages a reader can stop.</param>
/// <param name="ReplyTo">Where answers go when not to the shop (a contact message forwarded to the shop: the sender).</param>
public sealed record EmailMessage(string To, string Subject, string TextBody, string HtmlBody, IReadOnlyDictionary<string, string>? Headers = null, string? ReplyTo = null);

/// <summary>Delivers email (SMTP in production, .eml files in development). Implemented in Infrastructure.</summary>
public interface IEmailSender
{
    /// <summary>Sends one message; failures throw (callers that must not fail catch and log them).</summary>
    Task SendAsync(EmailMessage message, CancellationToken cancellationToken = default);
}

/// <summary>The account emails <see cref="EmailTemplates"/> can render, each in every supported language.</summary>
public enum EmailTemplate
{
    ConfirmEmail,
    ResetPassword,
    StaffInvitation,
    NewsletterConfirmation,

    /// <summary>Someone signed up with an address that already has an account: a password link for its owner.</summary>
    AccountExists
}

/// <summary>
/// Account email texts in every supported locale. Kept short and plain so they render well in any mail client;
/// the link is the only call to action.
/// </summary>
public static class EmailTemplates
{
    private sealed record Text(string Subject, string Intro, string Action, string Ignore);

    private static readonly Dictionary<(EmailTemplate, string), Text> Texts = new()
    {
        [(EmailTemplate.ConfirmEmail, "fa")] = new("تأیید ایمیل در {0}", "برای تأیید ایمیل خود روی پیوند زیر بزنید:", "تأیید ایمیل", "اگر شما این درخواست را نداده‌اید، این پیام را نادیده بگیرید."),
        [(EmailTemplate.ConfirmEmail, "en")] = new("Confirm your email for {0}", "Please confirm your email address with the link below:", "Confirm email", "If you did not request this, you can ignore this message."),
        [(EmailTemplate.ConfirmEmail, "hy")] = new("Հաստատեք ձեր էլ. փոստը {0}-ում", "Խնդրում ենք հաստատել ձեր էլ. հասցեն ստորև նշված հղումով՝", "Հաստատել էլ. փոստը", "Եթե դուք չեք կատարել այս հարցումը, անտեսեք այս նամակը։"),
        [(EmailTemplate.ConfirmEmail, "de")] = new("Bestätigen Sie Ihre E-Mail-Adresse bei {0}", "Bitte bestätigen Sie Ihre E-Mail-Adresse über den folgenden Link:", "E-Mail bestätigen", "Wenn Sie dies nicht angefordert haben, ignorieren Sie diese Nachricht."),
        [(EmailTemplate.ConfirmEmail, "ar")] = new("تأكيد بريدك الإلكتروني في {0}", "يرجى تأكيد عنوان بريدك الإلكتروني عبر الرابط أدناه:", "تأكيد البريد الإلكتروني", "إذا لم تطلب ذلك، يمكنك تجاهل هذه الرسالة."),

        [(EmailTemplate.ResetPassword, "fa")] = new("بازیابی رمز عبور در {0}", "برای انتخاب رمز عبور جدید روی پیوند زیر بزنید. این پیوند فقط یک بار و برای مدت کوتاهی معتبر است:", "انتخاب رمز جدید", "اگر شما درخواست بازیابی رمز نداده‌اید، این پیام را نادیده بگیرید؛ رمز فعلی شما تغییری نمی‌کند."),
        [(EmailTemplate.ResetPassword, "en")] = new("Reset your password for {0}", "Use the link below to choose a new password. It works once and only for a short time:", "Choose a new password", "If you did not ask to reset your password, ignore this message; your password stays the same."),
        [(EmailTemplate.ResetPassword, "hy")] = new("Գաղտնաբառի վերականգնում {0}-ում", "Օգտագործեք ստորև նշված հղումը նոր գաղտնաբառ ընտրելու համար։ Այն գործում է մեկ անգամ և կարճ ժամանակով՝", "Ընտրել նոր գաղտնաբառ", "Եթե դուք չեք խնդրել վերականգնել գաղտնաբառը, անտեսեք այս նամակը։"),
        [(EmailTemplate.ResetPassword, "de")] = new("Passwort zurücksetzen bei {0}", "Über den folgenden Link wählen Sie ein neues Passwort. Er funktioniert nur einmal und nur kurze Zeit:", "Neues Passwort wählen", "Wenn Sie kein neues Passwort angefordert haben, ignorieren Sie diese Nachricht; Ihr Passwort bleibt unverändert."),
        [(EmailTemplate.ResetPassword, "ar")] = new("إعادة تعيين كلمة المرور في {0}", "استخدم الرابط أدناه لاختيار كلمة مرور جديدة. يعمل مرة واحدة ولفترة قصيرة فقط:", "اختيار كلمة مرور جديدة", "إذا لم تطلب إعادة تعيين كلمة المرور، تجاهل هذه الرسالة؛ ستبقى كلمة المرور كما هي."),

        [(EmailTemplate.StaffInvitation, "fa")] = new("دعوت به همکاری در {0}", "شما برای همکاری در پنل مدیریت این فروشگاه دعوت شده‌اید. با همین ایمیل وارد شوید یا حساب بسازید و دعوت را در صفحهٔ حساب کاربری بپذیرید. این دعوت ۷ روز معتبر است.", "ورود و پذیرش دعوت", "اگر انتظار این دعوت را نداشتید، این پیام را نادیده بگیرید؛ تا وقتی دعوت را نپذیرید هیچ تغییری ایجاد نمی‌شود."),
        [(EmailTemplate.StaffInvitation, "en")] = new("You are invited to join the {0} team", "You have been invited to work in this shop's back office. Sign in or create an account with this email address, then accept the invitation on your account page. The invitation is valid for 7 days.", "Sign in and accept", "If you did not expect this, ignore this message; nothing changes unless you accept."),
        [(EmailTemplate.StaffInvitation, "hy")] = new("Հրավեր՝ միանալու {0}-ի թիմին", "Ձեզ հրավիրել են աշխատելու այս խանութի կառավարման վահանակում։ Մուտք գործեք կամ ստեղծեք հաշիվ այս էլ. հասցեով, ապա ընդունեք հրավերը ձեր հաշվի էջում։ Հրավերը գործում է 7 օր։", "Մուտք գործել և ընդունել", "Եթե չէիք սպասում այս հրավերին, անտեսեք այս նամակը․ ոչինչ չի փոխվի, քանի դեռ չեք ընդունել։"),
        [(EmailTemplate.StaffInvitation, "de")] = new("Einladung ins Team von {0}", "Sie wurden eingeladen, im Verwaltungsbereich dieses Shops mitzuarbeiten. Melden Sie sich mit dieser E-Mail-Adresse an oder erstellen Sie ein Konto und nehmen Sie die Einladung auf Ihrer Kontoseite an. Die Einladung ist 7 Tage gültig.", "Anmelden und annehmen", "Wenn Sie diese Einladung nicht erwartet haben, ignorieren Sie diese Nachricht; ohne Ihre Zustimmung ändert sich nichts."),
        [(EmailTemplate.NewsletterConfirmation, "fa")] = new("تأیید عضویت در خبرنامهٔ {0}", "برای دریافت خبرنامه (پیشنهادها و کالاهای تازه) عضویت خود را با پیوند زیر تأیید کنید. این پیوند ۷ روز معتبر است:", "تأیید عضویت", "اگر شما عضو نشده‌اید، این پیام را نادیده بگیرید؛ بدون تأیید هیچ خبرنامه‌ای برایتان فرستاده نمی‌شود."),
        [(EmailTemplate.NewsletterConfirmation, "en")] = new("Confirm your subscription to {0}", "To receive the newsletter (offers and new products), confirm your subscription with the link below. It is valid for 7 days:", "Confirm subscription", "If you did not subscribe, ignore this message; nothing is sent to you without confirmation."),
        [(EmailTemplate.NewsletterConfirmation, "hy")] = new("Հաստատեք բաժանորդագրությունը {0}-ի տեղեկագրին", "Տեղեկագիրը (առաջարկներ և նոր ապրանքներ) ստանալու համար հաստատեք բաժանորդագրությունը ստորև նշված հղումով։ Այն գործում է 7 օր՝", "Հաստատել բաժանորդագրությունը", "Եթե դուք չեք բաժանորդագրվել, անտեսեք այս նամակը․ առանց հաստատման ձեզ ոչինչ չի ուղարկվի։"),
        [(EmailTemplate.NewsletterConfirmation, "de")] = new("Bestätigen Sie Ihr Newsletter-Abonnement bei {0}", "Um den Newsletter (Angebote und neue Produkte) zu erhalten, bestätigen Sie Ihr Abonnement über den folgenden Link. Er ist 7 Tage gültig:", "Abonnement bestätigen", "Wenn Sie sich nicht angemeldet haben, ignorieren Sie diese Nachricht; ohne Bestätigung erhalten Sie nichts."),
        [(EmailTemplate.NewsletterConfirmation, "ar")] = new("تأكيد الاشتراك في نشرة {0}", "لتلقي النشرة البريدية (العروض والمنتجات الجديدة)، أكّد اشتراكك عبر الرابط أدناه. الرابط صالح لمدة 7 أيام:", "تأكيد الاشتراك", "إذا لم تشترك، تجاهل هذه الرسالة؛ لن يُرسل إليك شيء دون تأكيد."),

        [(EmailTemplate.AccountExists, "fa")] = new("حساب شما در {0}", "کسی (احتمالاً خودتان) خواست با این ایمیل حساب بسازد، ولی این ایمیل از پیش حساب دارد. با رمز عبور خود وارد شوید، یا با پیوند زیر رمز عبور تازه‌ای انتخاب کنید (ایمیل شما هم تأیید می‌شود). این پیوند فقط یک بار و برای مدت کوتاهی معتبر است:", "انتخاب رمز جدید", "اگر شما نبودید، این پیام را نادیده بگیرید؛ چیزی تغییر نکرده است."),
        [(EmailTemplate.AccountExists, "en")] = new("Your account at {0}", "Someone (probably you) tried to create an account with this email address, but it already has one. Sign in with your password, or choose a new password with the link below (this also confirms your email). It works once and only for a short time:", "Choose a new password", "If it was not you, ignore this message; nothing has changed."),
        [(EmailTemplate.AccountExists, "hy")] = new("Ձեր հաշիվը {0}-ում", "Ինչ-որ մեկը (հավանաբար դուք) փորձել է հաշիվ ստեղծել այս էլ. հասցեով, բայց այն արդեն հաշիվ ունի։ Մուտք գործեք ձեր գաղտնաբառով կամ ընտրեք նորը ստորև նշված հղումով (այն նաև հաստատում է ձեր էլ. փոստը)։ Այն գործում է մեկ անգամ և կարճ ժամանակով՝", "Ընտրել նոր գաղտնաբառ", "Եթե դա դուք չէիք, անտեսեք այս նամակը․ ոչինչ չի փոխվել։"),
        [(EmailTemplate.AccountExists, "de")] = new("Ihr Konto bei {0}", "Jemand (vermutlich Sie) wollte mit dieser E-Mail-Adresse ein Konto anlegen, aber es gibt bereits eines. Melden Sie sich mit Ihrem Passwort an oder wählen Sie über den folgenden Link ein neues (damit ist auch Ihre E-Mail-Adresse bestätigt). Er funktioniert nur einmal und nur kurze Zeit:", "Neues Passwort wählen", "Wenn Sie das nicht waren, ignorieren Sie diese Nachricht; es hat sich nichts geändert."),
        [(EmailTemplate.AccountExists, "ar")] = new("حسابك في {0}", "حاول شخص ما (ربما أنت) إنشاء حساب بهذا البريد الإلكتروني، لكن لديه حساب بالفعل. سجّل الدخول بكلمة المرور، أو اختر كلمة مرور جديدة عبر الرابط أدناه (وهذا يؤكد بريدك أيضًا). يعمل مرة واحدة ولفترة قصيرة فقط:", "اختيار كلمة مرور جديدة", "إذا لم تكن أنت، تجاهل هذه الرسالة؛ لم يتغير شيء."),

        [(EmailTemplate.StaffInvitation, "ar")] = new("دعوة للانضمام إلى فريق {0}", "تمت دعوتك للعمل في لوحة إدارة هذا المتجر. سجّل الدخول أو أنشئ حسابًا بهذا البريد الإلكتروني، ثم اقبل الدعوة في صفحة حسابك. الدعوة صالحة لمدة 7 أيام.", "تسجيل الدخول وقبول الدعوة", "إذا لم تكن تتوقع هذه الدعوة، تجاهل هذه الرسالة؛ لن يتغير شيء ما لم تقبلها.")
    };

    private static readonly HashSet<string> RtlLocales = new(["fa", "ar"], StringComparer.Ordinal);

    /// <summary>Builds the message; unknown locales fall back to <paramref name="fallbackLocale"/>.</summary>
    public static EmailMessage Render(
        EmailTemplate template, string locale, string fallbackLocale, string to, string storeName, Uri link)
    {
        ArgumentNullException.ThrowIfNull(link);

        var effectiveLocale = Texts.ContainsKey((template, locale)) ? locale : fallbackLocale;
        if (!Texts.TryGetValue((template, effectiveLocale), out var text))
        {
            effectiveLocale = "en";
            text = Texts[(template, effectiveLocale)];
        }

        var subject = string.Format(System.Globalization.CultureInfo.InvariantCulture, text.Subject, storeName);
        var url = link.AbsoluteUri;
        var textBody = $"{text.Intro}\n\n{url}\n\n{text.Ignore}\n\n— {storeName}";

        var dir = RtlLocales.Contains(effectiveLocale) ? "rtl" : "ltr";
        static string encode(string value) => System.Net.WebUtility.HtmlEncode(value);
        var htmlBody =
            $"<!doctype html><html lang=\"{effectiveLocale}\" dir=\"{dir}\"><body style=\"font-family:Tahoma,Arial,sans-serif;line-height:1.7\">" +
            $"<p>{encode(text.Intro)}</p>" +
            $"<p><a href=\"{encode(url)}\" style=\"display:inline-block;padding:10px 18px;background:#0f766e;color:#ffffff;border-radius:8px;text-decoration:none\">{encode(text.Action)}</a></p>" +
            $"<p style=\"color:#6b6b76;font-size:13px\">{encode(text.Ignore)}</p>" +
            $"<p>— {encode(storeName)}</p></body></html>";

        return new EmailMessage(to, subject, textBody, htmlBody);
    }
}
