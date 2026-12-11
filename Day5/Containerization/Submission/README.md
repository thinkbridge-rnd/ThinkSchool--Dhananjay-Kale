\# Day 5 – .NET Container Image Publishing



\## Objective



Build and publish a .NET 10 application as a container image using the built-in .NET container publishing support, without creating a Dockerfile. Run the container locally and verify the application through its health endpoint.



\## 1. Container Configuration



Added the following container properties to `QuotesApi.csproj`:



```xml

<ContainerImageName>quotes-api</ContainerImageName>

<ContainerImageTag>0.1.0</ContainerImageTag>

<ContainerBaseImage>mcr.microsoft.com/dotnet/aspnet:10.0-alpine</ContainerBaseImage>

```



\*\*Screenshot:\*\* `01-Container-Properties.png`



\## 2. Publish Container Image



Published the application as a Linux Alpine container image using:



```powershell

dotnet publish .\\Day5\\Containerization\\QuotesApi\\QuotesApi.csproj -r linux-musl-x64 /t:PublishContainer

```



\*\*Result:\*\* Build succeeded and the `quotes-api:0.1.0` container image was generated.



\*\*Screenshot:\*\* `02-Container-Publish.png`



\## 3. Run the Container



Started the container using:



```powershell

docker run --rm --name quotes-api-test -p 8081:8080 `

&#x20; -e ASPNETCORE\_HTTP\_PORTS=8080 `

&#x20; -e Jwt\_\_Key="ContainerTestSigningKey12345678901234567890" `

&#x20; -e ConnectionStrings\_\_Quotes="Data Source=/tmp/quotes.db" `

&#x20; quotes-api:0.1.0

```



\*\*Result:\*\*

\- The Quotes API started successfully inside the container.

\- The application listened on container port `8080`.

\- Host port `8081` was mapped to container port `8080`.

\- Host port `8081` was used because port `8080` was already occupied.

\- The database was configured to use `/tmp/quotes.db` inside the container.



\*\*Screenshot:\*\* `03-Container-Running.png`



\## 4. Health Endpoint Verification



Executed the following command:



```powershell

curl.exe -i http://localhost:8081/health

```



\*\*Response:\*\*



```http

HTTP/1.1 200 OK

Content-Type: application/json; charset=utf-8



{"status":"Healthy","service":"QuotesApi"}

```



\*\*Result:\*\* The health endpoint returned HTTP `200 OK`, confirming that the containerized Quotes API was running and responding successfully.



\*\*Screenshot:\*\* `04-Health-Check.png`



\## 5. Submission Evidence



| File | Evidence |

|---|---|

| `01-Container-Properties.png` | Container properties in the project file |

| `02-Container-Publish.png` | Successful container image publishing |

| `03-Container-Running.png` | Running Docker container |

| `04-Health-Check.png` | Successful health endpoint response |



\## 6. What Did I Learn This Session?



I learned how to publish a .NET 10 application directly as a container image using built-in .NET container publishing support without writing a Dockerfile. I also learned how to configure runtime environment variables, handle SQLite database paths inside a container, and verify the running application using a health endpoint.



\## 7. What Would Break This?



Incorrect container image settings, incompatible native dependencies, missing runtime environment variables, or an unwritable database path could prevent the container from starting successfully.



\## 8. GitHub Submission



\*\*Repository:\*\* ThinkSchool – ThinkBridge organization



\*\*Task folder:\*\* `Day5/Containerization`



\*\*Pull Request:\*\* To be added after pushing the completed branch.

