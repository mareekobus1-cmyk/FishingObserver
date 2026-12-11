# Copilot Instructions

## Project Guidelines
- Keep sandbox-only testing behavior explicitly inside the existing if (sandboxMode.Checked) branch rather than introducing a separate abstraction, so the user can read and understand the implementation directly.
- Avoid adding synthetic mouse clicks or other injected game inputs without explicit approval.