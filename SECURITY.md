# Security

## Your data and keys
- Images and settings are saved only on your computer.
- When you use Claude, your request and pictures of the image you are working on are sent to Anthropic so Claude can see them. This applies to the AI Assistant with Claude chosen, and to the Claude desktop app when it uses Mnemosyne through the connector. Unticking "Let Claude see the image" in AI > AI Settings stops the picture that goes with each request, but Claude can still look at the image with its View Canvas tool while it works.
- If you don't want your image sent anywhere, use a local AI model (Ollama or LM Studio). Image generation (Stable Diffusion) also stays on your computer while its server address is the default (127.0.0.1).
- Your Claude API key is stored encrypted on your PC (Windows protected storage) and is only sent to Anthropic when you use the Claude assistant.
- Never paste an API key into an issue, a pull request or a screenshot.

## Reporting a problem
If you find a security issue, please report it privately through this repository's **Security** tab ("Report a vulnerability") instead of opening a public issue.

If you don't see the "Report a vulnerability" button, open a GitHub issue that only asks for a private way to contact the maintainer. Don't include any details of the problem in that issue.
