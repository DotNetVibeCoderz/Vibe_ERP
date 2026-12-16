// Command bagusapp lists the posted sales invoices of the last 30 days.
package main

import (
	"context"
	"fmt"
	"log"
	"time"

	bagus "github.com/DotNetVibeCoderz/Vibe_ERP/Bagus.ERP/sdk/go"
)

func main() {
	erp, today, total := connect(), time.Now(), 0.0
	options := bagus.ListOptions{From: today.AddDate(0, 0, -30).Format(time.DateOnly), To: today.Format(time.DateOnly), Filters: map[string]string{"status": "Posted"}}
	for invoice, err := range erp.All(context.Background(), "sales-invoices", options) {
		if err != nil {
			log.Fatal(err)
		}
		amount, _ := invoice["total"].(float64)
		total += amount
		fmt.Printf("%v  %v  %18.2f\n", invoice["docNo"], invoice["date"], amount)
	}
	fmt.Printf("Total: %.2f\n", total)
}
