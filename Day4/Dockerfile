FROM mcr.microsoft.com/dotnet/sdk:10.0

WORKDIR /src

COPY . .

RUN dotnet restore Day4/ThinkSchool.sln

RUN mkdir -p /test-results

ENTRYPOINT ["dotnet", "test", "Day4/ThinkSchool.sln", "--configuration", "Release", "--logger", "trx", "--collect:XPlat Code Coverage", "--results-directory", "/test-results"]
