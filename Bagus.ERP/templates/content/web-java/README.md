# BagusApp

A public page where customers look up the status of an order, and a receiver for ERP webhooks.

1. In the ERP, open **Administration > Users and roles** and create an API client. Give its role only the permissions this program needs (`sales.sales-orders.read`, `platform.partners.read`).
2. Set `BAGUS_URL`, `BAGUS_CLIENT_ID` and `BAGUS_CLIENT_SECRET` in the environment. `.env.example` shows the names. Keep the secret out of source control.
3. Run `curl -fL --create-dirs -o lib/bagus-erp.jar https://github.com/DotNetVibeCoderz/Vibe_ERP/releases/download/bagus-erp-v1.2.0/bagus-erp-1.2.0.jar`, then `javac --release 17 -cp lib/bagus-erp.jar -d out src/app/Erp.java src/app/Main.java`.

The page asks for the order number *and* the customer code and shows only the status, because anyone can open it. Put it behind HTTPS and a rate limit before you publish it.

For webhooks, create a subscription to `http://<this server>/bagus` in the ERP and set `BAGUS_WEBHOOK_SECRET` to its secret. Deliveries can arrive twice; the receiver skips ids it has seen.

Then start it with `java -cp "out:lib/bagus-erp.jar" app.Main` (on Windows use `;` instead of `:`). With Maven, install the jar first: `mvn install:install-file -Dfile=lib/bagus-erp.jar -DgroupId=com.gravicode -DartifactId=bagus-erp -Dversion=1.2.0 -Dpackaging=jar`.
