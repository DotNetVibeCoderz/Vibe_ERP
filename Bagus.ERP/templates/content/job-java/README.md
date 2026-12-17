# BagusApp

Lists the posted sales invoices of the last 30 days. Change it into your own job.

1. In the ERP, open **Administration > Users and roles** and create an API client. Give its role only the permissions this program needs (`sales.sales-invoices.read`).
2. Set `BAGUS_URL`, `BAGUS_CLIENT_ID` and `BAGUS_CLIENT_SECRET` in the environment. `.env.example` shows the names. Keep the secret out of source control.
3. Run `curl -fL --create-dirs -o lib/bagus-erp.jar https://github.com/DotNetVibeCoderz/Vibe_ERP/releases/download/bagus-erp-v1.0.0/bagus-erp-1.0.0.jar`, then `javac --release 17 -cp lib/bagus-erp.jar -d out src/app/Erp.java src/app/Main.java`.

Then start it with `java -cp "out:lib/bagus-erp.jar" app.Main` (on Windows use `;` instead of `:`). With Maven, install the jar first: `mvn install:install-file -Dfile=lib/bagus-erp.jar -DgroupId=com.gravicode -DartifactId=bagus-erp -Dversion=1.0.0 -Dpackaging=jar`.
