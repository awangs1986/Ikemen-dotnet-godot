// Read-only route scanner: Go registration expressions and locked Lua source.
// It never instantiates a Lua state and never runs a game or an external script.
package main

import (
	"encoding/json"
	"fmt"
	lua "github.com/yuin/gopher-lua"
	"github.com/yuin/gopher-lua/ast"
	"github.com/yuin/gopher-lua/parse"
	ga "go/ast"
	"go/parser"
	"go/token"
	"os"
	"path/filepath"
	"reflect"
	"sort"
	"strconv"
	"strings"
)

type Registration struct {
	Name, Scope     string
	Start, End      int
	ReturnCounts    []string
	ArgumentReads   []string
	Pushes          []string
	DiagnosticSites []int
}
type Read struct {
	Unit, Name      string
	Line, Scope, PC int
	Write           bool
}
type Call struct {
	Unit, Name, Caller string
	Line               int
	Args               []string
	Use                string
}
type Findings struct {
	Registers []Registration
	Reads     []Read
	Calls     []Call
}

var results Findings
var apis = map[string]bool{}

func must(err error) {
	if err != nil {
		panic(err)
	}
}
func indexGo(path string) {
	raw, err := os.ReadFile(path)
	must(err)
	fs := token.NewFileSet()
	f, err := parser.ParseFile(fs, path, raw, 0)
	must(err)
	for _, decl := range f.Decls {
		fn, ok := decl.(*ga.FuncDecl)
		if !ok {
			continue
		}
		ga.Inspect(fn.Body, func(node ga.Node) bool {
			call, ok := node.(*ga.CallExpr)
			if !ok {
				return true
			}
			id, ok := call.Fun.(*ga.Ident)
			if !ok || id.Name != "luaRegister" {
				return true
			}
			label := call.Args[1].(*ga.BasicLit)
			name, e := strconv.Unquote(label.Value)
			must(e)
			if apis[name] {
				panic("duplicate registration " + name)
			}
			apis[name] = true
			body := call.Args[2].(*ga.FuncLit)
			item := Registration{Name: name, Scope: fn.Name.Name, Start: fs.Position(call.Pos()).Line, End: fs.Position(call.End()).Line}
			counts := map[string]bool{}
			ga.Inspect(body.Body, func(inner ga.Node) bool {
				switch z := inner.(type) {
				case *ga.CallExpr:
					var callee string
					switch fn := z.Fun.(type) {
					case *ga.Ident:
						if len(z.Args) < 1 {
							return true
						}
						if x, ok := z.Args[0].(*ga.Ident); !ok || x.Name != "l" {
							return true
						}
						callee = fn.Name
					case *ga.SelectorExpr:
						if x, ok := fn.X.(*ga.Ident); !ok || x.Name != "l" {
							return true
						}
						callee = "l." + fn.Sel.Name
					}
					at := fs.Position(z.Pos())
					switch callee {
					case "numArg", "strArg", "nilArg", "boolArg", "tableArg", "toUserData", "l.Get", "l.GetTop", "l.ToTable", "l.CheckString":
						item.ArgumentReads = append(item.ArgumentReads, fmt.Sprintf("%d:%s", at.Line, string(raw[at.Offset:fs.Position(z.End()).Offset])))
					case "l.Push":
						kind := "value"
						if c, ok := z.Args[0].(*ga.CallExpr); ok {
							kind = string(raw[fs.Position(c.Fun.Pos()).Offset:fs.Position(c.Fun.End()).Offset])
						}
						item.Pushes = append(item.Pushes, fmt.Sprintf("%d:%s", at.Line, kind))
					case "l.RaiseError", "userDataError":
						item.DiagnosticSites = append(item.DiagnosticSites, at.Line)
					}
				}
				return true
			})
			// A nested helper may read arguments, but its return value is not a Lua stack count.
			ga.Inspect(body.Body, func(inner ga.Node) bool {
				switch z := inner.(type) {
				case *ga.FuncLit:
					return false
				case *ga.ReturnStmt:
					if len(z.Results) != 1 {
						panic("expected one nret expression")
					}
					n := z.Results[0]
					expr := string(raw[fs.Position(n.Pos()).Offset:fs.Position(n.End()).Offset])
					if !counts[expr] {
						item.ReturnCounts = append(item.ReturnCounts, expr)
						counts[expr] = true
					}
				}
				return true
			})
			sort.Strings(item.ReturnCounts)
			results.Registers = append(results.Registers, item)
			return false
		})
	}
}
func lookup(unit string, p *lua.FunctionProto) {
	for pc, ins := range p.Code {
		op := int(ins >> 26)
		if op != lua.OP_GETGLOBAL && op != lua.OP_SETGLOBAL {
			continue
		}
		name := p.Constants[ins&0x3ffff].String()
		if apis[name] || name == "_G" || name == "loadstring" || name == "dofile" || name == "require" || name == "pcall" || name == "setfenv" {
			results.Reads = append(results.Reads, Read{unit, name, p.DbgSourcePositions[pc], p.LineDefined, pc, op == lua.OP_SETGLOBAL})
		}
	}
	for _, child := range p.FunctionPrototypes {
		lookup(unit, child)
	}
}
func describe(e ast.Expr) string {
	switch t := e.(type) {
	case *ast.StringExpr:
		return strconv.Quote(t.Value)
	case *ast.NumberExpr:
		return t.Value
	case *ast.FalseExpr:
		return "false"
	case *ast.TrueExpr:
		return "true"
	case *ast.NilExpr:
		return "nil"
	case *ast.IdentExpr:
		return t.Value
	case *ast.Comma3Expr:
		return "..."
	case *ast.TableExpr:
		return fmt.Sprintf("table[%d]", len(t.Fields))
	case *ast.FuncCallExpr:
		if t.Method != "" {
			return describe(t.Receiver) + ":" + t.Method + "()"
		}
		return describe(t.Func) + "()"
	case *ast.AttrGetExpr:
		if k, ok := t.Key.(*ast.StringExpr); ok {
			return describe(t.Object) + "." + k.Value
		}
		return describe(t.Object) + "[" + describe(t.Key) + "]"
	case *ast.UnaryMinusOpExpr:
		return "-" + describe(t.Expr)
	case *ast.UnaryNotOpExpr:
		return "not " + describe(t.Expr)
	case *ast.UnaryLenOpExpr:
		return "#" + describe(t.Expr)
	case *ast.ArithmeticOpExpr:
		return "(" + describe(t.Lhs) + t.Operator + describe(t.Rhs) + ")"
	case *ast.RelationalOpExpr:
		return "(" + describe(t.Lhs) + t.Operator + describe(t.Rhs) + ")"
	case *ast.LogicalOpExpr:
		return "(" + describe(t.Lhs) + " " + t.Operator + " " + describe(t.Rhs) + ")"
	case *ast.StringConcatOpExpr:
		return "(" + describe(t.Lhs) + ".." + describe(t.Rhs) + ")"
	case *ast.FunctionExpr:
		return fmt.Sprintf("function@%d", t.Line())
	}
	return "<expression>"
}
func children(v reflect.Value, unit, caller, use string) {
	if !v.IsValid() {
		return
	}
	switch v.Kind() {
	case reflect.Interface:
		if !v.IsNil() {
			children(v.Elem(), unit, caller, use)
		}
	case reflect.Ptr:
		if v.IsNil() {
			return
		}
		switch n := v.Interface().(type) {
		case *ast.FuncDefStmt:
			caller = describe(n.Name.Func)
			if n.Name.Method != "" {
				caller = describe(n.Name.Receiver) + ":" + n.Name.Method
			}
			children(reflect.ValueOf(n.Func.Stmts), unit, caller, "body")
			return
		case *ast.LocalAssignStmt:
			for i, e := range n.Exprs {
				if f, ok := e.(*ast.FunctionExpr); ok && i < len(n.Names) {
					children(reflect.ValueOf(f.Stmts), unit, n.Names[i], "body")
				} else {
					children(reflect.ValueOf(e), unit, caller, fmt.Sprintf("local[%d]", len(n.Names)))
				}
			}
			return
		case *ast.AssignStmt:
			for _, e := range n.Lhs {
				children(reflect.ValueOf(e), unit, caller, "lhs")
			}
			for i, e := range n.Rhs {
				if f, ok := e.(*ast.FunctionExpr); ok && i < len(n.Lhs) {
					children(reflect.ValueOf(f.Stmts), unit, describe(n.Lhs[i]), "body")
				} else {
					children(reflect.ValueOf(e), unit, caller, fmt.Sprintf("assign[%d]", len(n.Lhs)))
				}
			}
			return
		case *ast.FunctionExpr:
			caller += fmt.Sprintf("::<callback@%d>", n.Line())
		case *ast.FuncCallExpr:
			if id, ok := n.Func.(*ast.IdentExpr); ok {
				args := []string{}
				for _, a := range n.Args {
					args = append(args, describe(a))
				}
				results.Calls = append(results.Calls, Call{unit, id.Value, caller, n.Line(), args, use})
				if id.Value == "addHotkey" && len(n.Args) == 7 {
					code, ok := n.Args[6].(*ast.StringExpr)
					if !ok {
						panic("unresolved hotkey callback")
					}
					scan(fmt.Sprintf("%s#%d", unit, n.Line()), code.Value)
				}
			}
		}
		children(v.Elem(), unit, caller, use)
	case reflect.Struct:
		for i := 0; i < v.NumField(); i++ {
			if v.Field(i).CanInterface() {
				children(v.Field(i), unit, caller, v.Type().Name()+"."+v.Type().Field(i).Name)
			}
		}
	case reflect.Slice:
		for i := 0; i < v.Len(); i++ {
			children(v.Index(i), unit, caller, use)
		}
	}
}
func scan(name, body string) {
	tree, err := parse.Parse(strings.NewReader(body), name)
	must(err)
	children(reflect.ValueOf(tree), name, "<module>", "top")
	code, err := lua.Compile(tree, name)
	must(err)
	lookup(name, code)
}
func main() {
	root := os.Args[1]
	indexGo(filepath.Join(root, "src/script.go"))
	for _, name := range []string{"debug", "default", "main", "menu", "options", "start"} {
		body, err := os.ReadFile(filepath.Join(root, "external", "script", name+".lua"))
		must(err)
		scan(name, string(body))
	}
	// Independent scope controls: same-name locals/parameters, value aliases, field and string.
	scan("control", "getKey()\nlocal f=getKey\nf()\nlocal function x(getKey) getKey() end\nobj.getKey()\nlocal getKey=function() end\ngetKey()\nlocal s='getKey()'")
	must(json.NewEncoder(os.Stdout).Encode(results))
}
