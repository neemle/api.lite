# The one list of the folders the stages delete or create, outermost first. docker/test/run.sh (on the host, before any
# container starts) and docker/test/stage.sh (inside the container, right before it changes anything) both source this
# file and check each folder: a real folder of the repository or absent, never a symbolic link. Change the list here
# only.
readonly output_dirs=".dev-temp .dev-temp/test-results .dev-temp/test-results/unit .dev-temp/test-results/integration
.dev-temp/test-results/curl-dev .dev-temp/test-results/curl-prod
.dev-temp/test-results/prod .dev-temp/test-results/sast .dev-temp/test-results/leak
.dev-temp/test-results/dast
.dev-data .dev-data/nuget .dev-data/nuget-http .dev-data/codeql artifacts artifacts/.demo-packages"
