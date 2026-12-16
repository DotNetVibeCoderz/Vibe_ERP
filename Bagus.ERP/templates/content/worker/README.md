# BagusWorker

A service that reads the report *Items to reorder* every five minutes. Give its API client the permission `inventory.reports.read`, set `BAGUS_URL`, `BAGUS_CLIENT_ID` and `BAGUS_CLIENT_SECRET`, and run `dotnet run`. `dotnet publish` gives a program for systemd, a container or a Windows service (add `Microsoft.Extensions.Hosting.WindowsServices`).
