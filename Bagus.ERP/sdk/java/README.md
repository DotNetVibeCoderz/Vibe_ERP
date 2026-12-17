# Bagus ERP client for Java

No dependencies, Java 17 or later. On Maven Central:

```xml
<dependency><groupId>com.gravicode</groupId><artifactId>bagus-erp</artifactId><version>1.0.0</version></dependency>
```

```java
BagusClient erp = BagusClient.withClient("https://erp.example.com", id, secret);
var page = erp.list("partners", BagusClient.Query.search("jakarta"));
```

Build with `mvn package`. Test without Maven against a demo server:

```bash
javac --release 17 -d target/c $(find src -name '*.java')
BAGUS_URL=http://localhost:5080 java -cp target/c com.gravicode.bagus.ClientCheck
```

Dibuat oleh Gravicode Studios dipimpin oleh Kang Fadhil.
