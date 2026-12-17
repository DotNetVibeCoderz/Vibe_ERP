import { TypeInfo } from "./sites";

/** Code that reads this type, or this one record, with each SDK. Credentials come from environment variables, never from the code. */
export function sdkCode(language: string, type: TypeInfo, url: string, id?: string): string {
    const key = type.key, field = type.fields.find(f => f.name === "name" || f.name === "docNo")?.name ?? type.fields[0]?.name ?? "id";
    switch (language) {
        case "C#": return id
            ? `using BagusErp.Client;\n\nusing var erp = new BagusClient(new BagusOptions { BaseUrl = new Uri("${url}"), ClientId = Environment.GetEnvironmentVariable("BAGUS_CLIENT_ID"), ClientSecret = Environment.GetEnvironmentVariable("BAGUS_CLIENT_SECRET") });\nvar record = await erp.GetAsync("${key}", "${id}");\nConsole.WriteLine(record["${field}"]);\n`
            : `using BagusErp.Client;\n\nusing var erp = new BagusClient(new BagusOptions { BaseUrl = new Uri("${url}"), ClientId = Environment.GetEnvironmentVariable("BAGUS_CLIENT_ID"), ClientSecret = Environment.GetEnvironmentVariable("BAGUS_CLIENT_SECRET") });\nawait foreach (var record in erp.AllAsync("${key}"))\n    Console.WriteLine(record["${field}"]);\n`;
        case "TypeScript": return `import { BagusClient } from "bagus-erp";\n\nconst erp = new BagusClient({ baseUrl: "${url}", clientId: process.env.BAGUS_CLIENT_ID, clientSecret: process.env.BAGUS_CLIENT_SECRET });\n`
            + (id ? `const record = await erp.get("${key}", "${id}");\nconsole.log(record.${field});\n` : `for await (const record of erp.all("${key}")) console.log(record.${field});\n`);
        case "Python": return `import os\nfrom bagus_erp import BagusClient\n\nerp = BagusClient("${url}", client_id=os.environ["BAGUS_CLIENT_ID"], client_secret=os.environ["BAGUS_CLIENT_SECRET"])\n`
            + (id ? `record = erp.get("${key}", "${id}")\nprint(record["${field}"])\n` : `for record in erp.all("${key}"):\n    print(record["${field}"])\n`);
        case "Go": return `package main\n\nimport (\n\t"context"\n\t"fmt"\n\t"os"\n\n\tbagus "github.com/DotNetVibeCoderz/Vibe_ERP/Bagus.ERP/sdk/go"\n)\n\nfunc main() {\n\terp := bagus.New(bagus.Options{BaseURL: "${url}", ClientID: os.Getenv("BAGUS_CLIENT_ID"), ClientSecret: os.Getenv("BAGUS_CLIENT_SECRET")})\n`
            + (id ? `\trecord, err := erp.Get(context.Background(), "${key}", "${id}")\n\tif err != nil {\n\t\tpanic(err)\n\t}\n\tfmt.Println(record["${field}"])\n}\n` : `\tpage, err := erp.List(context.Background(), "${key}", bagus.ListOptions{Take: 200})\n\tif err != nil {\n\t\tpanic(err)\n\t}\n\tfor _, record := range page.Items {\n\t\tfmt.Println(record["${field}"])\n\t}\n}\n`);
        case "Java": return `import com.gravicode.bagus.BagusClient;\n\nvar erp = BagusClient.withClient("${url}", System.getenv("BAGUS_CLIENT_ID"), System.getenv("BAGUS_CLIENT_SECRET"));\n`
            + (id ? `var record = erp.get("${key}", "${id}");\nSystem.out.println(record.get("${field}"));\n` : `for (var record : erp.list("${key}", new BagusClient.Query(null, null, null, null, 200, null)).items()) System.out.println(record.get("${field}"));\n`);
        default: return "";
    }
}

export const CODE_LANGUAGES: Record<string, string> = { "C#": "csharp", TypeScript: "typescript", Python: "python", Go: "go", Java: "java" };
