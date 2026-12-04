# Firebase Social Login Setup (Google, Facebook, Apple)

This app uses **Firebase Authentication** for all social login (Google, Facebook, Apple). Architecture:

- **Client-side**: `_Layout.cshtml` loads the Firebase JS SDK and calls `signInWithPopup()` for whichever provider the user clicks.
- **Server-side**: The Firebase ID token is posted to `POST /api/FirebaseAuth/social-login` (`FirebaseAuthController.cs`), which verifies it with the **Firebase Admin SDK** and creates/signs in the matching `ApplicationUser` by email. This endpoint is provider-agnostic — it doesn't care whether the token came from Google, Facebook, or Apple.

Because of this, **Google already works end-to-end**. Facebook and Apple need to be turned on in three places: the provider's own developer portal, the Firebase Console, and this app's configuration.

---

## ⚠️ Security notice — read this first

This project used to load Firebase Admin credentials from a committed file, `src/BakkahHolding.Web/firebase-adminsdk.json`. That file contained a **live private key** and was tracked in git history (commit `4e90353`). It has now been:

- Removed from the working tree and added to `.gitignore`.
- Replaced with configuration read from `appsettings.json` (`Firebase:Admin:*`).

**This does not erase the key from git history.** Anyone with access to this repo's history (or a pushed remote/GitHub) can still recover the old key. You should:

1. Go to **Firebase Console → Project Settings → Service Accounts → Generate new private key**.
2. Update `Firebase:Admin:PrivateKey` (and `PrivateKeyId`) in your config with the **new** key.
3. Optionally revoke/delete the old key from the Service Accounts page so it can no longer be used even if someone finds it in history.
4. If this repo has already been pushed anywhere shared, consider scrubbing git history (`git filter-repo` / BFG) — ask for help with this if you want it done, it rewrites history and needs everyone to re-clone.

`appsettings.json` itself is committed to this repo (same as the DB password already in it), so treat it the same way you already treat that file. If you'd rather not keep real secrets in a tracked file, move the `Firebase` section into `appsettings.Development.json` (gitignored) locally, and supply the same values as environment variables (`Firebase__Admin__PrivateKey`, etc.) in production — the code reads from `IConfiguration`, so either source works without further changes.

---

## 1. Configuration reference (already wired into the code)

`appsettings.json` now has this shape:

```json
{
  "Firebase": {
    "Web": {
      "ApiKey": "...",
      "AuthDomain": "<project-id>.firebaseapp.com",
      "ProjectId": "...",
      "StorageBucket": "<project-id>.firebasestorage.app",
      "MessagingSenderId": "...",
      "AppId": "..."
    },
    "Admin": {
      "Type": "service_account",
      "ProjectId": "...",
      "PrivateKeyId": "...",
      "PrivateKey": "-----BEGIN PRIVATE KEY-----\n...\n-----END PRIVATE KEY-----\n",
      "ClientEmail": "firebase-adminsdk-...@....iam.gserviceaccount.com",
      "ClientId": "...",
      "AuthUri": "https://accounts.google.com/o/oauth2/auth",
      "TokenUri": "https://oauth2.googleapis.com/token",
      "AuthProviderX509CertUrl": "https://www.googleapis.com/oauth2/v1/certs",
      "ClientX509CertUrl": "https://www.googleapis.com/robot/v1/metadata/x509/..."
    }
  }
}
```

- **`Firebase:Web:*`** — public client config. These values are safe to expose in the browser by design (Firebase's security model doesn't rely on hiding them). Used by `Program.cs` → `_Layout.cshtml` (`firebase.initializeApp(...)`).
- **`Firebase:Admin:*`** — the service account used by the **Firebase Admin SDK** on the server (`Program.cs` builds a `GoogleCredential` from these values). This **is** sensitive — it's what got leaked before.

You get all of these values from **Firebase Console → Project Settings**:
- `Firebase:Web:*` → **General** tab → "Your apps" → the web app's config snippet.
- `Firebase:Admin:*` → **Service Accounts** tab → **Generate new private key** (downloads a JSON file with exactly these fields, just re-map `snake_case` → the `PascalCase` keys above).

Nothing else in the code needs to change to add more providers later — only the Firebase Console side and the buttons/JS (already done for Google/Facebook/Apple).

---

## 2. Facebook Login setup

### A. Facebook Developer Portal (developers.facebook.com)

1. Go to [developers.facebook.com/apps](https://developers.facebook.com/apps) → **Create App** (or use an existing one) → choose **Consumer** or **Business** type.
2. In the app dashboard, add the **Facebook Login** product.
3. Under **Facebook Login → Settings**, set **Valid OAuth Redirect URIs**. Firebase will show you the exact URI to paste here (see step B.3 below) — it looks like:
   ```
   https://<your-project-id>.firebaseapp.com/__/auth/handler
   ```
4. Under **App Settings → Basic**, copy the **App ID** and **App Secret** — you'll paste these into Firebase in the next step.
5. If the app is still in **Development Mode**, only added Facebook test users/admins can log in. Switch it to **Live** (App Review may require you to justify the `public_profile` and `email` permissions — these are usually auto-approved for basic login).

### B. Firebase Console

1. Go to **Firebase Console → Authentication → Sign-in method**.
2. Click **Facebook** → **Enable**.
3. Paste the **App ID** and **App Secret** from the Facebook app.
4. Copy the **OAuth redirect URI** Firebase shows you and paste it back into the Facebook app's **Valid OAuth Redirect URIs** (step A.3).
5. Save.

### C. In this app

Nothing else needed — the button (`#facebookLoginBtn` / `#registerFacebookBtn`) and `_signInWithFacebook()` JS are already wired in `_Layout.cshtml`, `_LoginModal.cshtml`, and `_RegisterModal.cshtml`.

---

## 3. Apple Sign-In setup

Apple requires a paid **Apple Developer Program** membership ($99/year).

### A. Apple Developer Portal (developer.apple.com)

1. Go to **Certificates, Identifiers & Profiles → Identifiers**.
2. Create an **App ID** (if you don't already have one for this app) with **Sign in with Apple** capability enabled.
3. Create a **Services ID** (this is the identifier Firebase will use):
   - Enable **Sign in with Apple** on it.
   - Click **Configure** next to it, and set:
     - **Primary App ID**: the App ID from step 2.
     - **Domains**: `<your-project-id>.firebaseapp.com`
     - **Return URLs**: `https://<your-project-id>.firebaseapp.com/__/auth/handler`
4. Go to **Keys** → create a new key with **Sign in with Apple** enabled, associated with the App ID from step 2. Download the `.p8` private key file — **you can only download it once**.
5. Note down: your **Team ID** (top right of the developer portal), the **Services ID** (from step 3), and the **Key ID** (from step 4).

### B. Firebase Console

1. Go to **Firebase Console → Authentication → Sign-in method**.
2. Click **Apple** → **Enable**.
3. Fill in:
   - **Services ID** (from A.3)
   - **Apple Team ID** (from A.5)
   - **Key ID** (from A.4/A.5)
   - **Private Key** — paste the contents of the `.p8` file from A.4.
4. Save.

### C. In this app

Nothing else needed — the button (`#appleLoginBtn` / `#registerAppleBtn`) and `_signInWithApple()` JS are already wired in `_Layout.cshtml`, `_LoginModal.cshtml`, and `_RegisterModal.cshtml`.

---

## 4. Testing

1. Update `Firebase:Web:*` / `Firebase:Admin:*` in your config with real values (see §1).
2. Run the app and open the Login or Register modal.
3. Click **Facebook** or **Apple**.
   - A popup should open for that provider's login.
   - After signing in, the popup closes and you should be redirected to your dashboard.
4. Common errors and what they mean:

| Error | Meaning |
|---|---|
| `auth/operation-not-allowed` | The provider isn't enabled yet in Firebase Console (§2B / §3B). |
| `auth/popup-closed-by-user` | User closed the popup — not a bug. |
| `auth/unauthorized-domain` | The domain you're testing on isn't in Firebase Console → Authentication → Settings → **Authorized domains**. Add `localhost` for local dev, and your real domain for production. |
| Apple: redirect_uri mismatch | The **Return URLs** in the Apple Services ID (A.3) don't exactly match what Firebase expects. Re-copy from Firebase Console. |
| Backend `401 Unauthorized` from `/api/FirebaseAuth/social-login` | The ID token failed Firebase Admin SDK verification — usually means `Firebase:Admin:*` config is wrong/stale, or the Admin SDK project doesn't match the Web project. |

---

## 5. Files touched by this setup

- `src/BakkahHolding.Web/appsettings.json` — `Firebase:Web:*` / `Firebase:Admin:*` config.
- `src/BakkahHolding.Web/Program.cs` — builds the Firebase Admin `GoogleCredential` from config.
- `src/BakkahHolding.Web/Views/Shared/_Layout.cshtml` — client Firebase init + `_signInWithGoogle/Facebook/Apple()`.
- `src/BakkahHolding.Web/Views/Shared/Components/_LoginModal.cshtml` / `_RegisterModal.cshtml` — the social login buttons.
- `src/BakkahHolding.Web/Controllers/FirebaseAuthController.cs` — provider-agnostic backend verification (unchanged).
- `src/BakkahHolding.Web/wwwroot/css/site.css` — `.btn-google` / `.btn-facebook` / `.btn-apple` button styles.
