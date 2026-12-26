// The test program of experiment E5. It is copied under many names; sing-box has to tell the copies apart.
//
//	labprog HOST PORTS          one connection per port (8001-8008,8010), prints which way each one took
//	labprog -udp HOST PORT      one datagram
//	labprog -stdin              reads "HOST PORTS" line by line and does the first form for each line
//	labprog -spawn EXE ARGS...  starts another program with the arguments and waits for it (helper process)
//	labprog -get URL            fetches a page with the names and routes of the system
//	labprog -slow URL A B       reads a big file, slowly for A seconds, then fast, B seconds at most
//	labprog -sleep SECONDS      does nothing
package main

import (
	"bufio"
	"fmt"
	"io"
	"net"
	"net/http"
	"os"
	"os/exec"
	"strconv"
	"strings"
	"sync"
	"time"
)

func ports(list string) (result []string) {
	for _, part := range strings.Split(list, ",") {
		first, last, isRange := strings.Cut(part, "-")
		if !isRange {
			result = append(result, first)
			continue
		}
		from, _ := strconv.Atoi(first)
		to, _ := strconv.Atoi(last)
		for port := from; port <= to; port++ {
			result = append(result, strconv.Itoa(port))
		}
	}
	return
}

func ask(host, port string) string {
	conn, err := net.DialTimeout("tcp", net.JoinHostPort(host, port), 15*time.Second)
	if err != nil {
		return "error " + err.Error()
	}
	defer conn.Close()
	conn.SetDeadline(time.Now().Add(15 * time.Second))
	fmt.Fprintf(conn, "GET /cli HTTP/1.0\r\nHost: %s\r\n\r\n", host)
	answer, _ := io.ReadAll(io.LimitReader(conn, 4096))
	_, way, found := strings.Cut(string(answer), "WAY=")
	if !found {
		return "no answer"
	}
	way, _, _ = strings.Cut(way, ";")
	return way
}

func round(host, list string) {
	var wait sync.WaitGroup
	for _, port := range ports(list) {
		wait.Add(1)
		go func() {
			defer wait.Done()
			fmt.Println(host, port, ask(host, port))
		}()
	}
	wait.Wait()
}

func main() {
	args := os.Args[1:]
	if len(args) == 0 {
		os.Exit(2)
	}
	switch args[0] {
	case "-stdin":
		lines := bufio.NewScanner(os.Stdin)
		for lines.Scan() {
			if words := strings.Fields(lines.Text()); len(words) == 2 {
				round(words[0], words[1])
				fmt.Println("done", words[0])
			}
		}
	case "-spawn":
		child := exec.Command(args[1], args[2:]...)
		child.Stdout, child.Stderr = os.Stdout, os.Stderr
		if err := child.Run(); err != nil {
			fmt.Println("error", err)
		}
	case "-udp":
		conn, err := net.Dial("udp", net.JoinHostPort(args[1], args[2]))
		if err != nil {
			fmt.Println("error", err)
			return
		}
		conn.Write([]byte("hello"))
		conn.SetReadDeadline(time.Now().Add(3 * time.Second))
		buffer := make([]byte, 100)
		n, err := conn.Read(buffer)
		fmt.Println("udp", string(buffer[:n]), err)
	case "-get":
		began := time.Now()
		client := http.Client{Timeout: 100 * time.Second}
		answer, err := client.Get(args[1])
		if err != nil { // the test page sometimes closes during the TLS start: one more try
			fmt.Println("first try:", err)
			answer, err = client.Get(args[1])
		}
		if err != nil {
			fmt.Println("error", err)
			return
		}
		body, _ := io.ReadAll(io.LimitReader(answer.Body, 4096))
		fmt.Printf("got %d after %.1f s: %s\n", answer.StatusCode, time.Since(began).Seconds(), body)
	case "-slow":
		slow, _ := strconv.Atoi(args[2])
		limit, _ := strconv.Atoi(args[3])
		answer, err := http.Get(args[1])
		if err != nil {
			fmt.Println("error", err)
			return
		}
		began, total, buffer := time.Now(), int64(0), make([]byte, 8192)
		for time.Since(began) < time.Duration(limit)*time.Second {
			n, err := answer.Body.Read(buffer)
			total += int64(n)
			if total == answer.ContentLength {
				fmt.Printf("complete with %d bytes\n", total)
				return
			}
			if err != nil {
				fmt.Printf("broken after %.1f s with %d of %d bytes: %v\n", time.Since(began).Seconds(), total, answer.ContentLength, err)
				return
			}
			if time.Since(began) < time.Duration(slow)*time.Second {
				time.Sleep(200 * time.Millisecond)
			}
		}
		fmt.Printf("alive after %d s with %d of %d bytes\n", limit, total, answer.ContentLength)
	case "-many": // HOST PORT COUNT PARALLEL: short connections, one after the other in several rows
		count, _ := strconv.Atoi(args[3])
		rows, _ := strconv.Atoi(args[4])
		var wait sync.WaitGroup
		for row := 0; row < rows; row++ {
			wait.Add(1)
			go func() {
				defer wait.Done()
				for i := row; i < count; i += rows {
					ask(args[1], args[2])
				}
			}()
		}
		wait.Wait()
	case "-udpopen": // udp4|udp|udp6 HOST PORT COUNT: datagrams from sockets that are not tied to one target
		count, _ := strconv.Atoi(args[4])
		target, _ := net.ResolveUDPAddr("udp", net.JoinHostPort(args[2], args[3]))
		var wait sync.WaitGroup
		for i := 0; i < count; i++ {
			wait.Add(1)
			time.Sleep(20 * time.Millisecond)
			go func() {
				defer wait.Done()
				conn, err := net.ListenPacket(args[1], ":0")
				if err != nil {
					fmt.Println("error", err)
					return
				}
				defer conn.Close()
				if _, err = conn.WriteTo([]byte("hello"), target); err != nil {
					fmt.Println("error", err)
				}
				conn.SetReadDeadline(time.Now().Add(4 * time.Second))
				conn.ReadFrom(make([]byte, 100))
			}()
		}
		wait.Wait()
	case "-udpexit": // HOST PORT MILLISECONDS: one datagram, and the program is gone after that time
		pause, _ := strconv.Atoi(args[3])
		if conn, err := net.Dial("udp", net.JoinHostPort(args[1], args[2])); err == nil {
			conn.Write([]byte("hello"))
		}
		time.Sleep(time.Duration(pause) * time.Millisecond)
		os.Exit(0)
	case "-udpclose": // HOST PORT COUNT: datagrams from sockets that are closed at once, while the program goes on
		count, _ := strconv.Atoi(args[3])
		for i := 0; i < count; i++ {
			if conn, err := net.Dial("udp", net.JoinHostPort(args[1], args[2])); err == nil {
				conn.Write([]byte("hello"))
				conn.Close()
			}
			time.Sleep(20 * time.Millisecond)
		}
		time.Sleep(2 * time.Second)
	case "-udpports": // udp4|udp6 HOST PORT FIRST COUNT MILLISECONDS LABEL: one datagram from each of COUNT fixed ports; 0 = the socket is closed at once
		first, _ := strconv.Atoi(args[4])
		count, _ := strconv.Atoi(args[5])
		pause, _ := strconv.Atoi(args[6])
		target, _ := net.ResolveUDPAddr(args[1], net.JoinHostPort(args[2], args[3]))
		var wait sync.WaitGroup
		var lock sync.Mutex
		sent, answers := 0, 0
		for i := 0; i < count; i++ {
			conn, err := net.ListenUDP(args[1], &net.UDPAddr{Port: first + i})
			if err != nil {
				fmt.Println("error", err)
				continue
			}
			if _, err = conn.WriteToUDP([]byte("LAB:"+args[7]+":"), target); err == nil {
				sent++
			}
			if pause == 0 {
				conn.Close()
				time.Sleep(20 * time.Millisecond)
				continue
			}
			wait.Add(1)
			time.Sleep(10 * time.Millisecond)
			go func() {
				defer wait.Done()
				defer conn.Close()
				until := time.Now().Add(time.Duration(pause) * time.Millisecond)
				conn.SetReadDeadline(until)
				if n, _, err := conn.ReadFromUDP(make([]byte, 100)); err == nil && n > 0 {
					lock.Lock()
					answers++
					lock.Unlock()
				}
				time.Sleep(time.Until(until))
			}()
		}
		wait.Wait()
		fmt.Printf("sent %d answers %d\n", sent, answers)
	case "-bound": // LOCAL HOST PORT COUNT LABEL: datagrams from sockets tied to one address of the computer
		count, _ := strconv.Atoi(args[4])
		local := net.ParseIP(args[1])
		target := &net.UDPAddr{IP: net.ParseIP(args[2])}
		target.Port, _ = strconv.Atoi(args[3])
		sent := 0
		for i := 0; i < count; i++ {
			conn, err := net.ListenUDP("udp", &net.UDPAddr{IP: local})
			if err != nil {
				fmt.Println("error", err)
				continue
			}
			if _, err = conn.WriteToUDP([]byte("LAB:"+args[5]+":"), target); err == nil {
				sent++
			}
			time.Sleep(30 * time.Millisecond)
			conn.Close()
		}
		fmt.Printf("sent %d\n", sent)
	case "-boundtcp": // LOCAL HOST PORT COUNT: connections from sockets tied to one address of the computer
		count, _ := strconv.Atoi(args[4])
		dialer := net.Dialer{Timeout: 3 * time.Second, LocalAddr: &net.TCPAddr{IP: net.ParseIP(args[1])}}
		connected := 0
		for i := 0; i < count; i++ {
			if conn, err := dialer.Dial("tcp", net.JoinHostPort(args[2], args[3])); err == nil {
				connected++
				conn.Close()
			}
		}
		fmt.Printf("connected %d\n", connected)
	case "-tcpexit": // HOST PORT: one request, and the program is gone without waiting for the answer
		if conn, err := net.DialTimeout("tcp", net.JoinHostPort(args[1], args[2]), 10*time.Second); err == nil {
			fmt.Fprintf(conn, "GET /cli HTTP/1.0\r\n\r\n")
		}
		os.Exit(0)
	case "-sleep":
		seconds, _ := strconv.Atoi(args[1])
		time.Sleep(time.Duration(seconds) * time.Second)
	default:
		round(args[0], args[1])
	}
}
