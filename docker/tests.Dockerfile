# All the automatic tests in Linux, as in CI: docker compose -f docker/compose.yml run --rm tests
FROM mcr.microsoft.com/dotnet/sdk:10.0
# Skia (the drawing of the screen tests) needs fontconfig.
RUN apt-get update && apt-get install -y --no-install-recommends libfontconfig1 && rm -rf /var/lib/apt/lists/*
WORKDIR /src
COPY . .
RUN dotnet restore FamilyFinance.slnx
RUN dotnet build FamilyFinance.slnx -c Release --no-restore
# The Android app is not built here (it needs the Android SDK); everything else is tested.
CMD ["bash", "-c", "dotnet test FamilyFinance.slnx -c Release --no-build --logger 'console;verbosity=minimal' && echo 'Всички тестове минаха. Снимките на екраните: out/screens'"]
