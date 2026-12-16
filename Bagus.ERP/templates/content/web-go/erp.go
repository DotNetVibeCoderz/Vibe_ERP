package main

import (
	"log"
	"os"

	bagus "github.com/DotNetVibeCoderz/Vibe_ERP/Bagus.ERP/sdk/go"
)

func setting(name string) string {
	v := os.Getenv(name)
	if v == "" {
		log.Fatalf("Set %s.", name)
	}
	return v
}

func connect() *bagus.Client {
	return bagus.New(bagus.Options{BaseURL: setting("BAGUS_URL"), ClientID: setting("BAGUS_CLIENT_ID"), ClientSecret: setting("BAGUS_CLIENT_SECRET")})
}
